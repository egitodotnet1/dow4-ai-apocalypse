using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

public sealed class Valkyrie : IFlight
{
    public static Dock Home => new(new(-1090,13.5f,-69),Quaternion.CreateFromAxisAngle(UnitY,PI/2),Zero);
    public Aircraft State { get; private set; }
    public Response Feedback { get; private set; }
    public bool Blocked { get; private set; }
    public bool RampLocked { get; private set; }
    public bool FinalApproach => plan.Final;
    public float Altitude { get; private set; }
    public ExpertPilot Expert { get; } = new();
    public void SeatExpert(bool occupied)
    {
        if(occupied==Expert.Active)return;
        PilotEnabled=occupied;
        if(occupied) Expert.Enter(State);
        else Expert.Exit();
    }
    public bool PilotEnabled { get; set; }
    public FlightFlow Flow { get; private set; }
    internal readonly VectorDrive Drive = new();
    bool flying, recovering;
    public float Bank => flying ? Drive.Roll : plan.Bank;
    public float Speed => Flat(State.Velocity).Length();
    public float Pitch => flying ? Atan2(Aim.Y,Flat(Aim).Length()) : plan.Elevation;
    public float Heading => plan.Heading;
    public float SightYaw => plan.AimYaw;
    public Vector3 Aim => flying ? Transform(UnitZ,State.Rotation) : Forward(SightYaw)*Cos(Pitch) + UnitY*Sin(Pitch);
    public Vector3 Nose => State.Feet + Transform(Airframe.Gun,State.Rotation);
    public int Rounds => main.Left;
    public int Rockets => pods.Left;
    public int Shots => main.Count+pods.Count;
    public float MainReady => main.ReadyIn;
    public float RocketReady => pods.ReadyIn;
    public float MainReload => main.Loading;
    public float RocketReload => pods.Loading;
    readonly FlightPlan plan = new();
    readonly Magazine main = new(42,10,2.35f), pods = new(8,3.6f,5.4f);
    bool ready, reloadHeld;
    float strike, kick, spool, currentLift;

    public void Reset(Aircraft craft)
    {
        if (!Sane(craft.Feet) || !Sane(craft.Velocity) || !Unit(craft.Rotation))
            throw new ArgumentException("Invalid skid pose",nameof(craft));
        State = craft with { Rotation=Quaternion.Normalize(craft.Rotation) };
        plan.Align(State.Rotation);
        Blocked = RampLocked = reloadHeld = false;
        Feedback = default;
        main.Reset();
        pods.Reset();
        Altitude = strike = kick = spool = currentLift = 0;
        if(Expert.Active)Expert.Enter(State);
        Flow=default;
        flying=recovering=false;
        Drive.Reset();
        ready = true;
    }

    public void Tick(float dt,Command command,IFlightWorld world)
    {
        if (!ready) throw new InvalidOperationException("Reset the aircraft before use");
        if (!(dt>0) || !float.IsFinite(dt)) return;
        ArgumentNullException.ThrowIfNull(world);
        dt = Min(.12f,dt);
        bool manual = command.Task == Orders.Manual;
        if(!manual && Expert.Active)SeatExpert(false);
        bool active=manual && PilotEnabled && (!State.Landed || command.RampClear && command.Input.Lift>.05f);
        if (active!=flying)
        {
            plan.Align(State.Rotation);
            recovering=flying && !State.Landed;
            Drive.Reset();
            flying=active;
        }
        Flow=default;
        FlightStick stick = manual ? command.Input : default;
        bool reload = stick.Reload && !reloadHeld;
        reloadHeld = stick.Reload;
        bool dock = Valid(command.Target);
        bool taxi = dock && command.Task is Orders.Approach or Orders.Land;
        if (!manual || !stick.Fire) main.Release();
        if (!manual || !stick.Secondary) pods.Release();
        strike *= Exp(-9*dt);
        kick *= Exp(-16*dt);
        Blocked = RampLocked = false;
        int n = (int)Ceiling(dt*(flying?180:90));
        float step = dt/n;
        float terrain = Airframe.Ground(world,State.Feet);
        if (!float.IsFinite(terrain)) { Stop(); return; }
        float gap = Max(0,State.Feet.Y-terrain);
        if (dock && Flat(State.Feet-command.Target.Feet).LengthSquared() < 64)
            gap = Min(gap,Max(0,State.Feet.Y-command.Target.Feet.Y));
        bool coupled = State.Landed && dock && Near(State.Feet,command.Target,dt);
        bool wantsFlight = manual && Axis(stick.Lift)>.05f ||
            taxi && (!coupled || command.Task==Orders.Approach);
        if (State.Landed && (!wantsFlight || !command.RampClear))
        {
            RampLocked = wantsFlight && !command.RampClear;
            if (coupled) Attach(command.Target);
            else
            {
                State = State with {Velocity=Zero};
                plan.Align(State.Rotation);
            }
        }
        else
        {
            if (flying) Pilot(world,command,stick,n,step,gap,dock);
            else Move(world,command,stick,dt,n,step,gap,manual,taxi,dock);
        }
        bool here = State.Landed && dock && DistanceSquared(State.Feet,command.Target.Feet)<.01f;
        Altitude = Max(0,State.Feet.Y-terrain);
        bool armed = manual && !Blocked && !State.Landed && command.RampClear;
        for (int i=0;i<n;i++) Weapons(world,stick,step,armed,reload && i==0);
        Mix(dt,stick,here);
    }

    static bool Valid(Dock d) => Unit(d.Rotation) && Sane(d.Feet) && Sane(d.Velocity);
    static bool Near(Vector3 at,Dock d,float dt)
        => Distance(at,d.Feet)<=.34f+Min(2,d.Velocity.Length()*dt*1.6f);

    static Quaternion Towards(Quaternion a,Quaternion b,float radians,out bool done)
    {
        float angle=2*Acos(Math.Clamp(Abs(Quaternion.Dot(a,b)),0,1));
        done=angle<=radians;
        return done?b:Quaternion.Normalize(Quaternion.Slerp(a,b,radians/angle));
    }

    void Pilot(IFlightWorld world,Command cmd,FlightStick stick,int n,float step,float gap,bool dock)
    {
        var at=State.Feet;
        var v=State.Velocity;
        var q=State.Rotation;
        Aircraft segment=State;
        stick=stick with {MousePitch=stick.MousePitch/n,MouseYaw=stick.MouseYaw/n};
        bool descend=stick.Lift<-.05f;
        for(int i=0;i<n;i++)
        {
            if(Expert.Active)
            {
                q=Expert.Turn(q,stick,step,v.Length(),gap);
                var right=Transform(UnitX,q);
                var up=Transform(UnitY,q);
                if(right.Y*right.Y+up.Y*up.Y>.0004f)Drive.Roll=Atan2(right.Y,up.Y);
            }
            else q=Drive.Turn(q,stick,step,v.Length(),gap);
            if(descend && gap<16 && v.Length()<20 && Abs(stick.MousePitch)<.0001f)
                q=Towards(q,Quaternion.CreateFromAxisAngle(UnitY,Yaw(q)),step*1.65f,out _);
            var motion=Expert.Active?Expert.Translation(stick):stick;
            Flow=Drive.Advance(ref at,ref v,q,motion,step,gap);
            at=Clamp(at,new(-Airframe.Edge,float.MinValue,-Airframe.Edge),
                        new(Airframe.Edge,Airframe.Ceiling,Airframe.Edge));
            // Bound the wing-tip chord during long input frames.
            if(i<n-1 && Abs(Quaternion.Dot(q,segment.Rotation))<.9992f)
            {
                if(Airframe.Blocked(world,segment,at,q)) { Stop(); Flow=default; return; }
                segment=new(at,q,v,false);
            }
        }
        plan.Align(q);
        bool upright=Dot(Transform(UnitY,q),UnitY)>.998f;
        if(!(dock && descend && upright && Land(cmd.Target,at,v,ref q,world)))
            Contact(at,q,v,descend && upright,world,segment);
        plan.Align(State.Rotation);
        if(Blocked || State.Landed) Flow=default;
    }

    void Move(IFlightWorld world,Command cmd,FlightStick stick,float dt,int n,float step,
              float gap,bool manual,bool taxi,bool dock)
    {
        var at = State.Feet;
        var v = State.Velocity;
        stick = stick with {MousePitch=stick.MousePitch/n,MouseYaw=stick.MouseYaw/n};
        for (int i=0;i<n;i++)
        {
            Vector3 wanted;
            var trial = new Aircraft(at,State.Rotation,v,false);
            if (manual) wanted = plan.Fly(step,stick,trial,gap);
            else if (taxi && float.IsFinite(cmd.Clearance))
            {
                var t = cmd.Target;
                var from = t with { Feet=t.Feet-t.Velocity*((n-i)*step) };
                wanted = plan.Guide(step,cmd with {Target=from},trial,gap);
            }
            else wanted = plan.Brake(step);
            wanted = Airframe.Restrain(at,wanted);
            float accel = Dot(Flat(wanted-v),Flat(v)) < 0 ? 35 : stick.Boost ? 34 : 26;
            Vector3 horizontal = Flat(v) + Limit(Flat(wanted-v),accel*step);
            float vertical = Change(v.Y,wanted.Y,37*step);
            Vector3 next = horizontal+UnitY*vertical;
            next=FlightLimit.Glide(at,v,next,step,accel);
            at += (v+next)*(.5f*step);
            v = next;
        }
        Quaternion q = plan.Attitude(v,gap);
        if(recovering)
        {
            q=Towards(State.Rotation,q,dt*2.3f,out bool done);
            recovering=!done;
        }
        if (!recovering && dock && (cmd.Task==Orders.Land || manual && stick.Lift<-.05f) && Land(cmd.Target,at,v,ref q,world))
            return;
        at.X = Math.Clamp(at.X,-Airframe.Edge,Airframe.Edge);
        at.Z = Math.Clamp(at.Z,-Airframe.Edge,Airframe.Edge);
        at.Y = Min(at.Y,Airframe.Ceiling);
        Contact(at,q,v,manual && stick.Lift<-.05f,world);
    }

    void Stop()
    {
        Blocked = true;
        strike = Max(strike,Math.Clamp(State.Velocity.Length()/24,.07f,1));
        State = State with {Velocity=Zero};
        plan.Align(State.Rotation);
    }

    void Contact(Vector3 at,Quaternion turn,Vector3 v,bool settle,IFlightWorld world,Aircraft? segment=null)
    {
        float floor = Airframe.Floor(world,at,turn);
        if (!float.IsFinite(floor) || floor>at.Y+.03f && floor>State.Feet.Y+.42f)
        {
            Stop();
            return;
        }
        bool landed = false;
        if (at.Y<=floor+.008f && v.Y<=0)
        {
            strike = Max(strike,Min(1,-v.Y/17));
            at.Y = floor;
            landed = settle && Flat(v).LengthSquared() < 16 && floor-Airframe.Ground(world,at)<.18f;
            v = landed ? Zero : Flat(v)*.85f;
        }
        if (Airframe.Blocked(world,segment??State,at,turn)) { Stop(); return; }
        State = new Aircraft(at,turn,v,landed);
    }

    bool Land(Dock dock,Vector3 at,Vector3 v,ref Quaternion turn,IFlightWorld world)
    {
        Vector3 d = at-dock.Feet;
        float radius = Flat(d).Length();
        if (radius>4 || d.Y>6 || d.Y< -1) return false;
        Vector3 drift = v-dock.Velocity;
        if (radius<2 && !flying) turn = Quaternion.Slerp(turn,dock.Rotation,Math.Clamp(1-d.Y/6,0,1));
        if (d.Y>.16f) return false;
        if (radius<.47f && Flat(drift).Length()<1.35f && Abs(drift.Y)<3.5f &&
            Abs(Angle(plan.Heading-Yaw(dock.Rotation))) < .20f)
        {
            if (Airframe.Blocked(world,State,dock.Feet,dock.Rotation)) { Stop();return true; }
            strike = Max(strike,Min(1,Abs(drift.Y)/14));
            Attach(dock);
            return true;
        }
        if (d.Y>0) return false;
        Stop();
        return true;
    }

    void Attach(Dock dock)
    {
        State = new Aircraft(dock.Feet,Quaternion.Normalize(dock.Rotation),dock.Velocity,true);
        plan.Align(State.Rotation);
    }

    void Weapons(IFlightWorld world,FlightStick s,float dt,bool live,bool reload)
    {
        main.Tick(dt,reload);
        pods.Tick(dt,reload);
        if (live && s.Fire && main.Consume())
        {
            world.Fire(new Discharge(0,0,Nose,Aim,24,0));
            kick = Max(kick,.23f);
        }
        if (live && s.Secondary && pods.Consume())
        {
            bool port = (pods.Count & 1)==1;
            Vector3 mount = Transform(port ? Airframe.Port : Airframe.Starboard,State.Rotation);
            Vector3 target = Nose + Aim*185;
            Vector3 start = State.Feet+mount;
            world.Fire(new Discharge(port?1:2,1,start,Normalize(target-start),85,3));
            kick = 1;
        }
    }

    void Mix(float dt,FlightStick input,bool here)
    {
        float lift = State.Landed ? 0 : Math.Clamp(.54f+State.Velocity.Y*.012f+Axis(input.Lift)*.24f,.09f,1);
        float engine = State.Landed ? .11f : Math.Clamp(.27f+Speed*.0058f+lift*.36f,.32f,1);
        if(Flow.Active)
        {
            engine=Math.Clamp(.24f+Drive.Thrust*.019f+Flow.Speed*.002f,.25f,1);
            lift=Math.Clamp(Flow.Downwash/285,0,1);
        }
        currentLift = Ease(currentLift,lift,9,dt);
        spool = Ease(spool,engine,5.7f,dt);
        Feedback = new Response(spool,currentLift,Expert.Active?Sin(Bank):Bank,Min(1,.05f*spool+.65f*kick),strike,here);
    }
}
