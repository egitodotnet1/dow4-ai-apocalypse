using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

public enum ReturnState { Idle, Braking, Searching, Driving, Joined, Denied }
public enum ReturnFault { None, Occupied, Link, Ground, Route, Blocked, Limit }

// One instance per manual handback. No player input, fire, target selection,
// spawn, route admission, ownership or release. Only the host grants access.
public sealed partial class ReturnPath
{
    readonly Tank tank,model;
    readonly ArmourApproach route;
    readonly IFlightWorld world;
    readonly RunningGear gear;
    readonly Vector3[] points=new Vector3[ArmourApproach.Capacity];
    readonly float[] lengths=new float[ArmourApproach.Capacity];
    readonly Vector3[] trail=new Vector3[32];
    readonly Vector3[] via=new Vector3[36];
    readonly int count,barrier;
    readonly Vector3 forward;
    int first,last,latest,remembered,planCount,iteration,corner,tries;
    float time,project,shortest,legAge,legBudget,credit;
    bool priority,afterExit,probe,reverse,flip,seenExit;
    Vector3 origin;
    Vector3? other;
    Vector3 velocity;

    public const float Spacing=25;
    const float PlanStep=.10f;
    const int Capacity=24;
    public ReturnState State {get;private set;}
    public ReturnFault Fault {get;private set;}
    public int Probes {get;private set;}
    public int Attempts {get;private set;}
    public int BlockedTicks {get;private set;}
    public int Retries=>tries;
    public bool Busy=>State is ReturnState.Braking or ReturnState.Searching or ReturnState.Driving;
    public bool Joined=>State==ReturnState.Joined;
    public float Time=>time;
    public Vector3 Goal=>planCount==0 ? tank.State.Feet : via[planCount-1];

    public ReturnPath(Tank vehicle,ArmourApproach approach,IFlightWorld ground)
    {
        tank=vehicle??throw new ArgumentNullException(nameof(vehicle));
        route=approach??throw new ArgumentNullException(nameof(approach));
        world=ground??throw new ArgumentNullException(nameof(ground));
        model=tank.IsOrk ? new KillBursta() : new Baneblade();
        gear=tank.IsOrk ? RunningGear.Ork : RunningGear.Guard;
        count=route.Copy(points);
        if (count==0) throw new ArgumentException("Empty route");
        barrier=-1;
        for (int i=0;i<count;i++)
        {
            if (i>0) lengths[i]=lengths[i-1]+Flat(points[i]-points[i-1]).Length();
            if (route.Shared && DistanceSquared(points[i],route.HoldPoint)<.01f) barrier=i;
        }
        if (route.Shared && (barrier<0 || barrier>=count-1)) throw new ArgumentException("Missing stop");
        if (barrier>=0) forward=Normalize(Flat(points[barrier+1]-points[barrier]));
    }

    // Optional while the player is driving. Save supported positions only.
    // An interruption or a displaced spawn invalidates the breadcrumb chain.
    public void Observe()
    {
        if (Busy || tank.Blocked || !Sane(tank.State.Feet)) return;
        var p=tank.State.Feet;
        if (route.From==6 && route.Released(tank)) seenExit=true;
        if (remembered>0)
        {
            float travel=Flat(p-trail[latest]).Length();
            if (travel<6) return;
            if (travel>14) remembered=0;
        }
        latest=(latest+1)%trail.Length;
        trail[latest]=p;
        remembered=Math.Min(remembered+1,trail.Length);
    }

    // Called after manual control has ceased. Safe to restart after denial.
    public void Find(bool ownsLink)
    {
        priority=ownsLink;
        time=credit=0;
        Attempts=Probes=tries=BlockedTicks=planCount=0;
        State=ReturnState.Braking;
        Fault=ReturnFault.None;
    }

    void Deny(ReturnFault cause)
    {
        Fault=cause;
        State=ReturnState.Denied;
    }

    static bool Stopped(Tank t) => t.Speed<.005f && t.Feedback.Lift<.003f;
    static Drive Brake(Tank t) => new(Brake:true,Weapon:t.Weapon);

    void Hold(float dt)
    {
        tank.Tick(dt,Brake(tank),world);
        if (tank.Blocked) BlockedTicks++;
    }

    // Use instead of the host's normal Tank.Tick on recovery frames, once per
    // bounded physics substep. The actual tank always receives exactly one
    // input. A stopped or failed return does not identify or fire at anyone.
    public ReturnState Tick(float dt,bool ownsLink,Vector3? otherFeet=null,
                            Vector3 otherVelocity=default,int budget=6)
    {
        if (!(dt>0 && dt<=.12f) || budget<1 || budget>24) throw new ArgumentOutOfRangeException();
        if (!Busy) return State;
        if (otherFeet.HasValue && (!Sane(otherFeet.Value) || !Sane(otherVelocity)))
        {
            Hold(dt);Deny(ReturnFault.Occupied);return State;
        }
        other=otherFeet;
        velocity=otherVelocity;
        time+=dt;
        if (priority!=ownsLink)
        {
            priority=ownsLink;
            State=ReturnState.Braking;
            planCount=0;
        }
        if (time>60 || !Sane(tank.State.Feet))
        {
            Hold(dt);
            Deny(ReturnFault.Limit);
            return State;
        }
        if (State==ReturnState.Driving)
        {
            Roll(dt);
            return State;
        }
        Hold(dt);
        if (!Stopped(tank)) return State;
        if (tank.Blocked) { Deny(ReturnFault.Blocked);return State; }
        if (!Separation(tank.State.Feet,tank.State.Feet,.3f)) { Deny(ReturnFault.Occupied);return State; }
        if (State==ReturnState.Braking) Prepare();
        // A faster display cannot shorten the crew's reaction time. Tie dry
        // work to the 30 Hz clock with a hard cap in each actual physics tick.
        credit=Min(budget+1,credit+dt*30*budget);
        int steps=Math.Min(budget,(int)(credit+.00001f));
        credit-=steps;
        for (int i=0;State==ReturnState.Searching && i<steps;i++) Search();
        return State;
    }

    bool Separation(Vector3 a,Vector3 b,float seconds)
    {
        if (!other.HasValue) return true;
        Vector3 gap=Flat(a-other.Value);
        Vector3 motion=Flat(b-a-velocity*seconds);
        float t=Math.Clamp(-Dot(gap,motion)/Max(motion.LengthSquared(),1e-8f),0,1);
        const float margin=Spacing+.45f;
        return (gap+t*motion).LengthSquared()>=margin*margin;
    }

    static float Signed(Vector3 a,Vector3 at,Vector3 normal) => Dot(Flat(a-at),normal);

    // An unadmitted driver may retreat from an overshoot but cannot advance
    // through the barrier. The host retains the link if the occupant has it.
    bool Legal(Vector3 a,Vector3 b)
    {
        if (!route.Shared || priority) return true;
        if (afterExit)
        {
            if (first<1) return false;
            var d=Normalize(Flat(points[first]-points[first-1]));
            return Signed(b,points[first-1],d)>17;
        }
        var delta=Flat(b-route.HoldPoint);
        if (delta.LengthSquared()<=42*42)
        {
            float current=Signed(a,route.HoldPoint,forward);
            float along=Dot(delta,forward);
            if (along>1.2f && along>current+.0005f) return false;
            if (barrier==0 && delta.LengthSquared()>34*34) return false;
        }
        // Do not cut through another part of the restricted lane in a detour.
        for(int i=barrier;i<count-1;i++)
        {
            var f=Flat(points[i+1]-points[i]);
            float len=f.Length();
            if (len<.05f) continue;
            var r=Flat(b-points[i]);
            float s=Math.Clamp(Dot(r,f)/len,0,len);
            if (i==barrier && s<13) continue;
            if ((r-f*(s/len)).LengthSquared()<10*10) return false;
        }
        return true;
    }

    void Prepare()
    {
        origin=tank.State.Feet;
        if (!Support(origin)) {Deny(ReturnFault.Ground);return;}
        first=0;
        last=count-1;
        afterExit=route.Shared && route.From==6 && !priority && !route.Holding;
        if (afterExit)
        {
            // Rejoin(false) would assign the original crest hold. Resume only
            // the already released suffix of the previous Leg instead.
            if (!route.Released(tank) && !seenExit) { Deny(ReturnFault.Link);return; }
            first=-1;
            for (int k=1;k<count;k++) if (DistanceSquared(route.Leg.Point,points[k])<.01f) first=k;
            if (first<1) {Deny(ReturnFault.Link);return;}
            first=Math.Max(1,first);
            // The active segment starts at first-1. Retain an 18 m buffer
            // beyond that knot when the original owner has already released.
        }
        else if (route.Shared && !priority)
        {
            last=barrier;
            float over=Signed(origin,route.HoldPoint,forward);
            if (over>12 && Flat(origin-route.HoldPoint).Length()<42 ||
                barrier==0 && Flat(origin-route.HoldPoint).Length()>34)
            {Deny(ReturnFault.Link);return;}
            if (Flat(origin-route.HoldPoint).Length()<40 &&
                !Separation(route.HoldPoint,route.HoldPoint,0))
            {Deny(ReturnFault.Occupied);return;}
        }
        int start=afterExit ? first-1 : first;
        project=lengths[start];
        shortest=Flat(origin-points[start]).Length();
        for(int i=start;i<last;i++)
        {
            var d=Flat(points[i+1]-points[i]);
            float length=d.Length();
            if (length<.01f)continue;
            var a=Flat(origin-points[i]);
            float s=Math.Clamp(Dot(a,d)/length,0,length);
            float err=(a-d*(s/length)).Length();
            if (err<=shortest) {shortest=err;project=lengths[i]+s;}
        }
        if (shortest>215 || !Legal(origin,origin)) {Deny(ReturnFault.Route);return;}
        iteration=0;
        probe=false;
        State=ReturnState.Searching;
    }

    bool Support(Vector3 p)
    {
        if (world is IRoad mask && !mask.Passable(p.X,p.Z,gear.Width))return false;
        return Chassis.Settle(gear,p,tank.Heading,world,out var ground,out var q,out _) &&
            Abs(ground.Y-p.Y)<.23f && Abs(Quaternion.Dot(q,tank.State.Rotation))>.997f;
    }
}
