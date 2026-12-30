using System;
using System.Numerics;
using Princeps.Transit;
using static System.MathF;

namespace Princeps.Sunreach;

// A short traffic forecast on the published march and the crew's existing
// road. Never mutates the march, driver, waypoints, firing gate or hull.
// Braking occurs under the same chassis simulation as a pedal input.
internal sealed class RightOfWay
{
    internal int Stops {get;private set;}
    internal float Seconds {get;private set;}
    internal bool Waiting {get;private set;}
    float probe;
    float paceLimit;
    internal float Following {get;private set;}
    internal bool Pacing=>Waiting&&paceLimit>0;
    Waypoints previous;
    internal void Cancel()
    {
        Waiting=false;
        previous=null;
        probe=paceLimit=0;
    }

    static Vector2 XZ(Vector3 v)=>new(v.X,v.Z);

    // Linear interpolation between sampled march stations is conservative
    // to a few metres. Keep a margin wider than the largest outboard toe,
    // plus a tank's front corner and the sub-second forecast spacing.
    static Vector2 March(Parade route,float ahead)
    {
        float beat=route.Phase+ahead/(float)route.Period;
        int span=(int)beat;
        int i=(route.Index+span)%route.Sequences;
        int j=(i+1)%route.Sequences;
        return Vector2.Lerp(XZ(route.Sites[i].Center),XZ(route.Sites[j].Center),beat-span);
    }

    // On an exposed pass a tank cannot simply stand in the Titan's
    // path until the uphill arm becomes available. It can drive the
    // existing outer fork to its supply point and return after the step.
    internal int Diversions {get;private set;}
    internal bool Threatened(Parade route,Tank t)
    {
        var at=XZ(t.State.Feet);
        if(Vector2.DistanceSquared(at,XZ(route.Root.Position))>495*495)return false;
        for(int s=0;s<=86;s++)
            if(Vector2.DistanceSquared(at,March(route,s))<72*72)return true;
        return false;
    }
    internal void Divert()=>Diversions++;

    static bool Conflict(Parade route,Tank t,ArmourApproach path,bool held,bool summit)
    {
        var p=XZ(t.State.Feet);
        if(!summit&&Vector2.DistanceSquared(p,XZ(route.Root.Position))>730*730)return false;
        var leg=path.Leg;
        Span<Vector3> road=stackalloc Vector3[ArmourApproach.Capacity];
        int count=path.Copy(road);
        int end=count-1;
        if(path.Holding&&!summit)while(end>0&&road[end]!=path.HoldPoint)end--;
        int next=summit?1:end+1-leg.Count+leg.Index;
        if(next<0||next>end)return false;
        float pace=t.IsOrk?20.3f:18.6f;
        float pull=t.IsOrk?6.4f:5.95f;
        float speed=t.Speed;
        var stop=p+XZ(t.State.Velocity)*(speed/36);
        // Once a pass is occupied the driver spends 19 s capturing
        // and may need to wait for the shared climb. The sweep of an
        // approaching foot can cover the bay itself. Check the whole
        // stop and the time to drive clear before committing to it.
        bool pass=(summit||!path.Holding) && path.To is 9 or 2;
        // A crew following the same road as the Titan will accelerate
        // again after release. Releasing on the shortened preview from
        // rest made the driver inch forward and brake every second.
        // Keep the physically measured stopping place above. Simulate
        // the next clear run at road speed and look through the next
        // bends before allowing a waiting column to roll.
        bool following=held&&!pass&&!summit;
        if(following)speed=pace;
        float horizon=summit?92:pass?24:following?64:18;
        float buffer=following?80:held?74:69;
        float arrival=-1;
        bool crossing=false;
        for(float s=.5f;s<=horizon;s+=.5f)
        {
            var giant=March(route,s);
            // A newly detected conflict must not send a tank that is
            // already waiting safely back into the crossing on the next
            // probe just because its preview now looks farther ahead.
            if(s<=12&&Vector2.DistanceSquared(stop,giant)<66*66)return false;
            if(crossing)continue;
            float stride=(speed+Min(pace,speed+.5f*pull))*.25f;
            speed=Min(pace,speed+.5f*pull);
            while(next<=end)
            {
                var v=XZ(road[next])-p;
                float d=v.Length();
                if(d>stride)
                {
                    p+=v*(stride/d);
                    break;
                }
                p+=v;
                stride-=d;
                next++;
            }
            if(next>end&&arrival<0)
            {
                arrival=s;
                // The final position remains occupied while capturing.
                horizon=s+(pass?41:20);
            }
            crossing=Vector2.DistanceSquared(p,giant)<buffer*buffer;
            if(summit&&!crossing)
            {
                // The climb and bends cost time even on an empty lane.
                crossing=Vector2.DistanceSquared(p,March(route,s+8))<buffer*buffer||
                         Vector2.DistanceSquared(p,March(route,s+16))<buffer*buffer;
            }
        }
        return crossing;
    }

    // Only follow a receding machine on the separate uphill arm.
    // Even on a curve, a vehicle cannot cover more than its total
    // travelled distance toward a future foot position. Reserve a
    // full road-speed stop before spending that distance budget.
    static float Follow(Parade march,Tank t)
    {
        var p=XZ(t.State.Feet);
        float d=Vector2.Distance(p,March(march,0));
        if(Vector2.Distance(p,March(march,4))<d+4)return 0;
        float v=10;
        float margin=82+Max(0,(t.Speed*t.Speed-100)/10);
        for(int s=1;s<=18;s++)
            v=Min(v,(Vector2.Distance(p,March(march,s))-margin)/s);
        return v>=1.4f?v:0;
    }

    internal void Roll(Tank t,float dt,RoadCrew crew,ShotWorld world,Waypoints route)
    {
        // Same turn, dynamic clearance, shot vetoes and waypoint updates
        // as RoadCrew.Tick while the driver is following the march.
        var order=crew.Order(t,dt,route,null,2,world.Caps,true);
        var gear=t.IsOrk?RunningGear.Ork:RunningGear.Guard;
        float max=paceLimit/(order.Boost?gear.Road:gear.Cruise);
        var limited=order with {Throttle=Min(order.Throttle,max)};
        world.Begin(false,null,dt);
        try{t.Tick(dt,world.Screen(t,limited,dt),world);}
        finally{world.End();}
    }

    internal bool Brake(District city,Tank t,ArmourApproach path,float dt,bool summit=false)
    {
        probe-=dt;
        if(probe<=0||previous!=path.Leg)
        {
            previous=path.Leg;
            bool next=Conflict(city.Route,t,path,Waiting,summit);
            bool stopped=Waiting&&!Pacing;
            paceLimit=next&&!summit&&path.To==6&&path.Holding?
                Follow(city.Route,t):0;
            if(next&&!stopped&&paceLimit==0)Stops++;
            Waiting=next;
            probe=Waiting&&!Pacing?.32f:.18f;
        }
        if(Pacing)Following+=dt;
        else if(Waiting)Seconds+=dt;
        return Waiting&&!Pacing;
    }
}
