using System;
using System.Numerics;
using Princeps.Transit;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

internal sealed class Front
{
    internal readonly Boarders Infantry;
    internal readonly Airlift West,East;
    internal readonly Regiment Models;
    internal DescentBook AirPoses {get;set;}
    internal readonly Warkopta Kopta;
    internal readonly Airfield Apron;
    internal readonly District City;
    internal readonly Atlas Paths;
    internal float Closest=float.MaxValue;
    internal int AirHolds {get;private set;}
    internal bool Launch=true;
    internal bool Drops {set{West.Insert=East.Insert=value;}}
    Vector3 previousCentre;
    Quaternion previousTurn;
    internal readonly SkyDetail Defenders=new();
    internal Contest Match=>Infantry.Match;
    internal Front(District town,Airfield apron,float first=19)
    {
        City=town;
        previousCentre=town.Frame.Center;
        previousTurn=town.Frame.Turn;
        Apron=apron;
        using(var input=District.Checked(Charter.Roads,Charter.Paths))Paths=new Atlas(town.Map,input);
        using(var jersey=District.Checked(Charter.Recruits,Charter.Colours))Models=new Regiment(jersey);
        Infantry=new Boarders(Paths,City.Hull){SkyOrders=Defenders};
        Kopta=new Warkopta();
        West=new Airlift(1,apron.Transport,Infantry,apron.Traffic,first);
        var service=new Ferry(apron.Art.Ramp,-1,Kopta);
        service.LowerLane=West.Ship;
        service.Berth.Follow(town.Frame,0);
        East=new Airlift(-1,service,Infantry,new Traffic(town,apron.Ground),first);
        West.World.Other=(origin,dir,reach,radius)=>Separation(East.Ship.Air,origin,dir,reach,radius);
        East.World.Other=(origin,dir,reach,radius)=>Separation(West.Ship.Air,origin,dir,reach,radius);
    }
    internal static float Separation(Aircraft plane,Vector3 start,Vector3 ray,float limit,float radius)
    {
        var delta=start-plane.Feet;
        if(delta.LengthSquared()>(limit+radius+26)*(limit+radius+26))return limit;
        var turn=Quaternion.Conjugate(plane.Rotation);
        var p=Transform(delta,turn);
        var d=Transform(ray,turn);
        var bound=new Vector3(11.96f,5.15f,15.49f)+new Vector3(radius);
        p-=new Vector3(0,5.15f,1.24f);
        var inv=new Vector3(Recip(d.X),Recip(d.Y),Recip(d.Z));
        var low=(-bound-p)*inv;
        var high=(bound-p)*inv;
        var a=Vector3.Min(low,high);
        var b=Vector3.Max(low,high);
        float first=Max(0,Max(a.X,Max(a.Y,a.Z)));
        float last=Min(limit,Min(b.X,Min(b.Y,b.Z)));
        return last>=first?first:limit;
    }
    static float Recip(float f)=>Abs(f)<1e-7f?CopySign(1e9f,f):1/f;

    internal void Update(float dt,Journey rider,bool active,FlightStick stick=default)
    {
        if(!(dt>0)||!float.IsFinite(dt))return;
        var centre=City.Frame.Center;
        var turn=City.Frame.Turn;
        // Foot traffic is substepped at low render rates to check each threshold.
        int frames=Math.Max(1,(int)Ceiling(dt*30));
        float step=dt/frames;
        if(frames>1)
            stick=stick with {MouseYaw=stick.MouseYaw/frames,MousePitch=stick.MousePitch/frames};
        for(int k=0;k<frames;k++)
        {
            // When a long frame is subdivided, carry both pads through
            // the same intermediate turns and time steps as the aircraft.
            // Otherwise a dock can jump free of an already attached skid.
            float u=(k+1f)/frames;
            var at=k==frames-1?centre:Lerp(previousCentre,centre,u);
            var facing=k==frames-1?turn:Quaternion.Normalize(Quaternion.Slerp(previousTurn,turn,u));
            West.Ship.Berth.Follow(at,facing,step);
            East.Ship.Berth.Follow(at,facing,step);
            bool dispatch=Launch&&Match.Result==Outcome.Open;
            West.DropFrame(at,facing,step);
            East.DropFrame(at,facing,step);
            West.Tick(step,rider,stick,false,dispatch);
            East.Tick(step,null,default,false,dispatch);
            float spacing=Distance(East.Ship.Air.Feet,West.Ship.Air.Feet);
            Closest=Min(Closest,spacing);
            if(Kopta.Blocked||West.Ship.Ship.Blocked)AirHolds++;
            if(active&&rider!=null&&!rider.Dead&&rider.Rider.OnDeck)
                Infantry.Rider(true,rider.Man.Foot,rider.Man.Height,Math.Max(0,(int)(100-rider.Injury)),0);
            else Infantry.Rider(false,Zero,0,0,0);
            int health=Infantry.Owner.Health;
            Infantry.Tick(step);
            if(health>Infantry.Owner.Health)rider?.Wound(health-Infantry.Owner.Health);
        }
        previousCentre=centre;
        previousTurn=turn;
    }
}
