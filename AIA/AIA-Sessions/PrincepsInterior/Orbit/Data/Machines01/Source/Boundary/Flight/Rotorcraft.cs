using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

public sealed class Warkopta : Rotorcraft
{
    public static Dock Home => new(new(1095,13.5f,-47.5f),Quaternion.CreateFromAxisAngle(UnitY,-PI/2),Zero);
    public Warkopta():base(true) { }
}

public sealed class Deffkopta : Rotorcraft
{
    public static Dock Home => new(new(1074.5f,13.5f,63.5f),Quaternion.CreateFromAxisAngle(UnitY,-PI/2),Zero);
    public Deffkopta():base(false) { }
}

public abstract class Rotorcraft : IFlight
{
    readonly FlightPlan plan=new();
    readonly RotorHull hull;
    readonly Magazine main,pods;
    bool ready,reloadHeld;
    float kick,impact,power,lift;
    public bool Transport {get;}
    public Aircraft State {get;private set;}
    public Response Feedback {get;private set;}
    public bool Blocked {get;private set;}
    public bool RampLocked {get;private set;}
    public float Altitude {get;private set;}
    public bool FinalApproach => plan.Final;
    public float Bank => plan.Bank;
    public float Speed => Flat(State.Velocity).Length();
    public float Pitch => plan.Elevation;
    public float Heading => plan.Heading;
    public float SightYaw => plan.AimYaw;
    public Vector3 Aim => Forward(SightYaw)*Cos(Pitch)+UnitY*Sin(Pitch);
    public Vector3 PilotEye => hull.Eye;
    public Vector3 Nose => World((main.Count&1)==0 ? hull.LeftGun : hull.RightGun);
    public Vector3 Pod => World((pods.Count&1)==0 ? hull.LeftPod : hull.RightPod);
    public int Rounds => main.Left;
    public int Rockets => pods.Left;
    public int Shots => main.Count+pods.Count;
    public float MainReady => Max(0,main.ReadyIn);
    public float RocketReady => Max(0,pods.ReadyIn);
    public float MainReload => main.Loading;
    public float RocketReload => pods.Loading;
    public AirSight Sight => new(State,SightYaw,Pitch,Altitude,Nose,Pod,185,Blocked,
        (pods.Count&1)==0 ? 1 : 2,MainReady,RocketReady,Transport ? 24 : 20,85,3);

    internal Rotorcraft(bool transport)
    {
        Transport=transport;
        hull=transport ? RotorHull.Heavy : RotorHull.Light;
        main=transport ? new Magazine(42,10,2.35f) : new Magazine(48,12,2.44f);
        pods=transport ? new Magazine(8,3.6f,5.4f) : new Magazine(6,3.6f,4.6f);
    }

    Vector3 World(Vector3 p) => State.Feet+Transform(p,State.Rotation);

    public void Reset(Aircraft craft)
    {
        if (!Sane(craft.Feet) || !Sane(craft.Velocity) || !Unit(craft.Rotation))
            throw new ArgumentException("Invalid skid pose",nameof(craft));
        State=craft with {Rotation=Quaternion.Normalize(craft.Rotation)};
        plan.Align(State.Rotation);
        main.Reset();pods.Reset();
        Blocked=RampLocked=reloadHeld=false;
        kick=impact=power=lift=Altitude=0;
        Feedback=default;
        ready=true;
    }

    public void Tick(float dt,Command command,IFlightWorld world)
    {
        if (!ready) throw new InvalidOperationException("Reset the rotorcraft before use");
        if (!(dt>0) || !float.IsFinite(dt)) return;
        ArgumentNullException.ThrowIfNull(world);
        dt=Min(dt,.12f);
        var dock=command.Target;
        bool berth=Unit(dock.Rotation) && Sane(dock.Feet) && Sane(dock.Velocity);
        bool manual=command.Task==Orders.Manual;
        bool auto=command.Task is Orders.Approach or Orders.Land && berth && float.IsFinite(command.Clearance);
        var input=manual ? command.Input : default;
        bool reload=input.Reload && !reloadHeld;
        reloadHeld=input.Reload;
        if (!input.Fire) main.Release();
        if (!input.Secondary) pods.Release();
        kick*=Exp(-17*dt);
        impact*=Exp(-8*dt);
        Blocked=RampLocked=false;
        float ground=Airframe.Ground(world,State.Feet);
        if (!float.IsFinite(ground)) {Stop();return;}
        float gap=Max(0,State.Feet.Y-ground);
        var offset=State.Feet-dock.Feet;
        if (berth && Flat(offset).LengthSquared()<64) gap=Max(0,Min(gap,offset.Y));
        bool attached=berth && State.Landed && offset.Length()<=.34f+Min(2,dock.Velocity.Length()*dt*1.6f);
        bool go=auto && (!attached || command.Task==Orders.Approach) || manual && Axis(input.Lift)>.05f;
        int ticks=(int)Ceiling(dt*90);
        float step=dt/ticks;
        if (State.Landed && (!go || !command.RampClear))
        {
            RampLocked=go && !command.RampClear;
            if (attached) Attach(dock);
            else {State=State with {Velocity=Zero};plan.Align(State.Rotation);}
        }
        else
        {
            var pos=State.Feet;
            var v=State.Velocity;
            var stick=input with {MouseYaw=input.MouseYaw/ticks,MousePitch=input.MousePitch/ticks};
            for (int i=0;i<ticks;i++)
            {
                Vector3 goal;
                var craft=new Aircraft(pos,State.Rotation,v,false);
                if (manual)
                {
                    goal=plan.Fly(step,stick,craft,gap);
                    // Keep the shared docking response at low speed. The
                    // light scout has more lateral thrust for orbiting.
                    if (!Transport)
                    {
                        goal+=Right(plan.Heading)*(Axis(stick.Strafe)*7.35f);
                        goal+=Flat(goal)*.08f;
                    }
                    else goal-=Flat(goal)*.087f;
                }
                else if (auto)
                {
                    Dock moving=dock with {Feet=dock.Feet-dock.Velocity*((ticks-i)*step)};
                    goal=plan.Guide(step,command with {Target=moving},craft,gap);
                }
                else goal=plan.Brake(step);
                goal=Airframe.Restrain(pos,goal);
                var delta=Flat(goal-v);
                bool braking=Dot(delta,Flat(v))<0;
                float rate=braking ? 35 : stick.Boost ? 34 : 26;
                if (!Transport) rate*=1.32f;
                Vector3 next=Flat(v)+Limit(delta,rate*step)+UnitY*Change(v.Y,goal.Y,(Transport ? 37 : 45)*step);
                next=FlightLimit.Glide(pos,v,next,step,rate);
                pos+=(v+next)*(.5f*step);
                v=next;
            }
            bool down=manual && Axis(input.Lift)<-.05f;
            Travel(world,dock,berth && (down || command.Task==Orders.Land),down,pos,v,plan.Attitude(v,gap));
        }
        Altitude=Max(0,State.Feet.Y-ground);
        bool here=State.Landed && berth && DistanceSquared(State.Feet,dock.Feet)<.01f;
        bool live=manual && command.RampClear && !Blocked && !State.Landed;
        for (int i=0;i<ticks;i++) Guns(world,step,input,reload && i==0,live);
        float push=State.Landed ? 0 : Math.Clamp(.55f+State.Velocity.Y*.012f+Axis(input.Lift)*.22f,.08f,1);
        lift=Ease(lift,push,9,dt);
        power=Ease(power,State.Landed ? .12f : Math.Clamp(.29f+.0056f*Speed+push*.34f,.32f,1),6.1f,dt);
        Feedback=new(power,lift,Bank,Min(1,.075f*power+.58f*kick),impact,here);
    }

    void Attach(Dock dock)
    {
        State=new(dock.Feet,Quaternion.Normalize(dock.Rotation),dock.Velocity,true);
        plan.Align(State.Rotation);
    }

    void Stop()
    {
        Blocked=true;
        impact=Max(impact,Math.Clamp(State.Velocity.Length()/24,.08f,1));
        State=State with {Velocity=Zero};
        plan.Align(State.Rotation);
    }

    void Travel(IFlightWorld world,Dock dock,bool approach,bool down,Vector3 at,Vector3 v,Quaternion q)
    {
        if (approach)
        {
            var offset=at-dock.Feet;
            float range=Flat(offset).Length();
            var relative=v-dock.Velocity;
            if (range<2 && offset.Y is >= -1 and <=6)
                q=Quaternion.Slerp(q,dock.Rotation,Math.Clamp(1-offset.Y/6,0,1));
            if (range<4 && offset.Y is >= -1 and <=.16f)
            {
                if (range<.47f && Flat(relative).Length()<1.35f && Abs(relative.Y)<3.5f &&
                    Abs(Angle(Heading-Yaw(dock.Rotation)))<.20f)
                {
                    if (hull.Blocked(world,State,dock.Feet,dock.Rotation)) { Stop();return; }
                    impact=Max(impact,Min(1,Abs(relative.Y)/14));
                    Attach(dock);
                    return;
                }
                if (offset.Y<=0) { Stop();return; }
            }
        }
        at.X=Math.Clamp(at.X,-Airframe.Edge,Airframe.Edge);
        at.Z=Math.Clamp(at.Z,-Airframe.Edge,Airframe.Edge);
        at.Y=Min(at.Y,Airframe.Ceiling);
        float floor=hull.Support(world,at,q);
        if (!float.IsFinite(floor) || floor>at.Y+.03f && floor>State.Feet.Y+.42f)
        {
            Stop();return;
        }
        bool grounded=false;
        if (at.Y<=floor+.008f && v.Y<=0)
        {
            impact=Max(impact,Min(1,-v.Y/17));
            at.Y=floor;
            grounded=down && Flat(v).LengthSquared()<16 && floor-Airframe.Ground(world,at)<.18f;
            v=grounded ? Zero : Flat(v)*.85f;
        }
        if (hull.Blocked(world,State,at,q)) {Stop();return;}
        State=new(at,q,v,grounded);
    }

    void Guns(IFlightWorld world,float dt,FlightStick input,bool reload,bool live)
    {
        main.Tick(dt,reload);pods.Tick(dt,reload);
        if (!live) return;
        // Retain actual hardpoints across an ammo decrement or handover.
        Vector3 start=Nose;
        if (input.Fire && main.Consume())
        {
            world.Fire(new Discharge(0,0,start,Aim,Transport ? 24 : 20,0));
            kick=Max(kick,.24f);
        }
        if (input.Secondary)
        {
            Vector3 pod=Pod;
            int mount=(pods.Count&1)==0 ? 1 : 2;
            if (pods.Consume())
            {
                world.Fire(new Discharge(mount,1,pod,Normalize(start+Aim*185-pod),85,3));
                kick=1;
            }
        }
    }
}
