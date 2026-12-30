using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

public sealed partial class ReturnPath
{
    Vector3 Along(float metres)
    {
        int start=afterExit ? first-1 : first;
        if (start==last) return points[last];
        float s=Math.Clamp(metres,lengths[start],lengths[last]);
        for (int i=start;i<last;i++)
        {
            if (s>lengths[i+1]) continue;
            return Lerp(points[i],points[i+1],(s-lengths[i])/Max(lengths[i+1]-lengths[i],1e-5f));
        }
        return points[last];
    }

    // Candidate 0 starts with a direct pull toward the authorized segment.
    // Other candidates reverse, follow recorded player positions or move the
    // merge point along the road. Short bends on either side can avoid cover.
    bool Candidate(int k)
    {
        planCount=0;
        if (k==2 && remembered<2) return false;
        float bias=k switch {
            0 or 1=>5, 2 or 3=>0, 4=>-12, 5=>16, 6=>-25, 7=>30,
            8 or 9 or 10 or 11=>2, 12 or 13=>-16, 14 or 15=>16,
            16 or 17=>-34, 18 or 19=>36, 20 or 21=>-47, _=>48 };
        float s=Math.Clamp(project+bias,0,lengths[last]);
        if (route.Shared && !priority && !afterExit && last>0 && k>1)
            s=Min(s,Max(0,lengths[last]-3.4f));
        if (afterExit)
        {
            float min=lengths[first-1]+18.5f;
            if (min>lengths[first]) return false;
            s=Math.Clamp(s,min,lengths[first]);
        }
        var anchor=Along(s);
        var line=Flat(anchor-origin);
        float n=line.Length();
        if (n>130 && k!=2) return false;
        if (!Legal(anchor,anchor) || !Separation(anchor,anchor,.45f)) return false;
        float y=world.Height(anchor.X,anchor.Z);
        if (!float.IsFinite(y) || world is IRoad mask && !mask.Passable(anchor.X,anchor.Z,gear.Width))
            return false;
        anchor.Y=y;
        if (k==2)
        {
            Vector3 previous=origin;
            float nearest=shortest;
            int chosen=0;
            for (int i=0;i<remembered && planCount<via.Length-1;i++)
            {
                var p=trail[(latest+trail.Length-i)%trail.Length];
                float distance=Flat(previous-p).Length();
                if (distance>14)break;
                if (distance<3)continue;
                if (!Legal(previous,p)) break;
                via[planCount++]=p;
                previous=p;
                float gap=Flat(anchor-p).Length();
                if (gap<nearest) {nearest=gap;chosen=planCount;}
                if (gap<3) break;
            }
            if (chosen==0) return false;
            planCount=chosen;
        }
        else if(k>=8)
        {
            if (n<3) return false;
            var right=Cross(UnitY,line/n);
            float side=(k%2==0 ? -1 : 1)*(k<10 ? 11 : k<16 ? 19 : k<20 ? 26 : 34);
            var bend=origin+line*.44f+right*side;
            bend.Y=world.Height(bend.X,bend.Z);
            if (!Sane(bend) || !Legal(origin,bend) || !Separation(bend,bend,.5f)) return false;
            via[planCount++]=bend;
        }
        via[planCount++]=anchor;
        flip=k==1;
        return true;
    }

    static bool Reverse(Tank t,Vector3 p,bool opposite)
    {
        var d=Flat(p-t.State.Feet);
        bool back=Dot(d,Forward(t.Heading))<-.19f*d.Length();
        return back!=opposite;
    }

    static Drive Guide(Tank t,Vector3 target,bool back)
    {
        var d=Flat(target-t.State.Feet);
        float dist=d.Length();
        if (dist<=.82f) return Brake(t);
        float error=Angle(Yaw(d)+(back ? PI : 0)-t.Heading);
        float turn=Math.Clamp(error*2.96f,-1,1);
        float scale=back ? (t.IsOrk ? RunningGear.Ork.Reverse : RunningGear.Guard.Reverse)
                         : (t.IsOrk ? RunningGear.Ork.Cruise : RunningGear.Guard.Cruise);
        float speed=Min(8.5f,Sqrt(Max(0,7.5f*(dist-.7f))));
        speed*=Math.Clamp(1.15f-Abs(error)*5,0,1);
        float throttle=speed/scale;
        return new Drive(Math.Clamp(back ? -throttle : throttle,-1,1),turn,Weapon:t.Weapon);
    }

    static bool Reached(Tank body,Vector3 aim) =>
        Flat(aim-body.State.Feet).LengthSquared()<=.9f*.9f && Stopped(body);

    void StartCorner(Tank t)
    {
        reverse=Reverse(t,via[corner],flip && corner==0);
        legAge=0;
        legBudget=7+Flat(via[corner]-t.State.Feet).Length()*.25f;
    }

    void Search()
    {
        if (!probe)
        {
            if (iteration>=Capacity)
            {
                Deny(Fault==ReturnFault.None ? ReturnFault.Route : Fault);
                return;
            }
            Attempts++;
            if (!Candidate(iteration++)) return;
            probe=true;
            model.Reset(new(origin,tank.State.Rotation,Zero));
            corner=0;
            StartCorner(model);
        }
        Probes++;
        var a=model.State.Feet;
        model.Tick(PlanStep,Guide(model,via[corner],reverse),world);
        var b=model.State.Feet;
        legAge+=PlanStep;
        if (model.Blocked || legAge>legBudget || !Legal(a,b))
        {
            Fault=model.Blocked ? ReturnFault.Ground : ReturnFault.Route;
            probe=false;return;
        }
        if (!Separation(a,b,.3f))
        {
            Fault=ReturnFault.Occupied;
            probe=false;return;
        }
        if (!Reached(model,via[corner]))return;
        if (++corner<planCount) {StartCorner(model);return;}
        // The dry run never moves the live route's cursor.
        if (Flat(via[planCount-1]-b).LengthSquared()>1 || Abs(world.Height(b.X,b.Z)-b.Y)>1.35f)
        {
            probe=false;
            Fault=ReturnFault.Route;
            return;
        }
        State=ReturnState.Driving;
        Fault=ReturnFault.None;
        corner=0;
        StartCorner(tank);
    }

    void Retry(ReturnFault fault)
    {
        Fault=fault;
        if (++tries>2) { Deny(fault);return; }
        State=ReturnState.Braking;
    }

    void Roll(float dt)
    {
        var at=tank.State.Feet;
        legAge+=dt;
        var f=Forward(tank.Heading);
        float speed=tank.SignedSpeed;
        float brake=Abs(speed)/18;
        float ahead=Abs(speed)*(dt+brake*.5f)+.19f;
        var q=at+CopySign(ahead,Abs(speed)<.03f ? reverse ? -1 : 1 : speed)*f;
        if (!Separation(at,q,dt+brake+.22f))
        {
            Hold(dt);
            Retry(ReturnFault.Occupied);
            return;
        }
        if (!Legal(at,q) && Abs(speed)>.03f || legAge>legBudget)
        {
            Hold(dt);
            Retry(ReturnFault.Link);
            return;
        }
        var command=Guide(tank,via[corner],reverse);
        tank.Tick(dt,command,world);
        if (tank.Blocked)
        {
            BlockedTicks++;
            Retry(ReturnFault.Blocked);
            return;
        }
        if (!Reached(tank,via[corner]))return;
        if (++corner<planCount) {StartCorner(tank);return;}
        var p=tank.State.Feet;
        if (!Support(p) || !Legal(p,p) || !Separation(p,p,.45f))
        {Retry(ReturnFault.Ground);return;}
        if (afterExit)
        {
            if (!route.Released(tank)) {Deny(ReturnFault.Link);return;}
            route.Leg.Advance(p);
        }
        else if (!route.Rejoin(world,p,priority))
        {Retry(ReturnFault.Route);return;}
        State=ReturnState.Joined;
        Fault=ReturnFault.None;
    }
}
