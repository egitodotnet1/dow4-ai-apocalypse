using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

public sealed class Baneblade : Tank
{
    public static Dock Home => new(new(-961,12.88648f,17),Quaternion.CreateFromAxisAngle(UnitY,PI/2),Zero);
    public Baneblade() : base(false) { }
}

public sealed class KillBursta : Tank
{
    public static Dock Home => new(new(951.5f,13.452022f,-38.5f),Quaternion.CreateFromAxisAngle(UnitY,-PI/2),Zero);
    public KillBursta() : base(true) { }
}

public abstract class Tank
{
    readonly RunningGear gear;
    readonly Magazine cannon, siege, secondary;
    bool ready, reloadHeld, seated;
    float speed, yawRate, power, strike, roughness, punch;
    float mainAge, lightAge, hullAge;
    int mount;
    public bool IsOrk { get; }
    public Tracked State { get; private set; }
    public Response Feedback { get; private set; }
    public bool Blocked { get; private set; }
    public bool Occluded { get; private set; }
    public bool Traversing => Dot(Aim,Sight)<.9992f;
    public float Speed => Abs(speed);
    public float SignedSpeed => speed;
    public float Heading { get; private set; }
    public float SightYaw { get; private set; }
    public float Pitch { get; private set; }
    public float Turret { get; private set; }
    public float Elevation { get; private set; }
    public float FixedYaw { get; private set; }
    public float FixedPitch { get; private set; }
    internal float PortYaw { get; private set; }
    internal float StarboardYaw { get; private set; }
    internal float PortLaser { get; private set; }
    internal float StarboardLaser { get; private set; }
    internal float ForeYaw { get; private set; }
    internal bool FiringPort { get; private set; }
    public float LeftMetres { get; private set; }
    public float RightMetres { get; private set; }
    public float MainKick { get; private set; }
    public float LightKick { get; private set; }
    public float HullKick { get; private set; }
    public Vector3 Sight => Forward(SightYaw)*Cos(Pitch)+UnitY*Sin(Pitch);
    public Vector3 Aim { get; private set; }
    public Vector3 Nose { get; private set; }
    public int Weapon { get; private set; }
    public int Shots => cannon.Count+siege.Count+secondary.Count;
    public int Rounds => Active.Left;
    public float ReadyIn => Max(0,Active.ReadyIn);
    public float Reload => Active.Loading;
    Magazine Active => Weapon==3 ? siege : Weapon==4 ? secondary : cannon;
    bool Fixed => Weapon==3 || (IsOrk && Weapon==2);
    internal float Height => gear.Crown;
    internal JointPose Pose(Joint id) => IsOrk ? Hardpoints.Ork(id,this) : Hardpoints.Guard(id,this);

    internal Tank(bool ork)
    {
        IsOrk=ork;
        gear=ork ? RunningGear.Ork : RunningGear.Guard;
        cannon=new Magazine(1,1,ork ? 4.35f : 3.15f);
        siege=new Magazine(1,1,4.6f);
        secondary=ork ? new Magazine(60,10,3.1f) : new Magazine(32,7.5f,2.58f);
    }

    public void Reset(Dock dock)
    {
        if (!Unit(dock.Rotation) || !Sane(dock.Feet)) throw new ArgumentException("Invalid ground pose",nameof(dock));
        State=new(dock.Feet,Quaternion.Normalize(dock.Rotation),Zero);
        Heading=SightYaw=Yaw(State.Rotation);
        Pitch=Asin(Math.Clamp(Transform(UnitZ,State.Rotation).Y,-1,1));
        LeftMetres=RightMetres=MainKick=LightKick=HullKick=0;
        mainAge=lightAge=hullAge=4;
        PortYaw=StarboardYaw=PortLaser=StarboardLaser=ForeYaw=0;
        FiringPort=false;
        Turret=Elevation=FixedYaw=FixedPitch=speed=yawRate=power=strike=roughness=punch=0;
        Blocked=Occluded=reloadHeld=seated=false;
        Weapon=2;
        cannon.Reset();
        siege.Reset();
        secondary.Reset();
        Feedback=default;
        ready=true;
        Solve();
    }

    public void Tick(float dt,Drive input,IFlightWorld world)
    {
        if (!ready) throw new InvalidOperationException("Reset the tank before use");
        if (!(dt>0) || !float.IsFinite(dt)) return;
        ArgumentNullException.ThrowIfNull(world);
        dt=Min(.12f,dt);
        float throttle=input.Brake ? 0 : Axis(input.Throttle);
        float yaw=input.Brake ? 0 : Axis(input.Turn);
        bool reload=input.Reload && !reloadHeld;
        reloadHeld=input.Reload;
        Weapon=input.Weapon switch { 4=>4,3 when !IsOrk=>3,_=>2 };
        SightYaw=Angle(SightYaw+Math.Clamp(Safe(input.MouseYaw),-PI,PI));
        Pitch=Math.Clamp(Pitch+Math.Clamp(Safe(input.MousePitch),-PI,PI),-29*Rad,47*Rad);
        strike*=Exp(-8*dt);
        punch*=Exp(-13*dt);
        mainAge=Min(4,mainAge+dt);
        lightAge=Min(4,lightAge+dt);
        hullAge=Min(4,hullAge+dt);
        MainKick=IsOrk ? Stroke.Bursta(mainAge) : Stroke.Heavy(mainAge);
        HullKick=Stroke.Siege(hullAge);
        LightKick=Stroke.Coax(lightAge);
        Blocked=Occluded=false;
        bool grounded=Move(dt,throttle,yaw,input.Brake,input.Boost,world);
        Traverse(dt);
        Solve();
        Fire(dt,input.Fire && grounded,reload,world);
        float rpm=Max(Speed/gear.Road,Max(Abs(yawRate)/gear.Traverse,Abs(throttle)*.61f));
        power=Ease(power,.12f+.88f*rpm,rpm>power ? 5.6f : 3.2f,dt);
        Feedback=new(power,Abs(yawRate)/gear.Traverse,yawRate*.067f,
            Max(punch,Min(.27f,roughness*Speed*.072f)),strike,false);
    }

    bool Move(float dt,float throttle,float steering,bool brake,bool high,IFlightWorld world)
    {
        if (!seated)
        {
            // Set the wheels on the local grade once, before sweeping away from
            // the spawn. A horizontal pose on a ramp starts embedded at one end.
            if (!Chassis.Settle(gear,State.Feet,Heading,world,out var origin,out var slope,out _) ||
                Abs(origin.Y-State.Feet.Y)>.86f)
            {
                Blocked=true;
                return false;
            }
            State=new(origin,slope,Zero);
            seated=true;
        }
        float pull=gear.Pull;
        float desired=throttle*(throttle>=0 ? high ? gear.Road : gear.Cruise : gear.Reverse);
        float grade=Transform(UnitZ,State.Rotation).Y;
        float rate=brake ? 18 : throttle==0 ? 6.4f : throttle*speed<0 ? 13
            : Max(2.2f,pull-9.81f*grade*Sign(throttle));
        float travel=Chassis.Integrate(ref speed,desired,rate,dt);
        float turn=steering*gear.Traverse*(1-.47f*Speed/gear.Road);
        float delta=Chassis.Integrate(ref yawRate,turn,(brake ? 370 : 166)*Rad,dt);
        float yaw=Angle(Heading+delta);
        Vector3 at=State.Feet+Forward(Heading+delta*.5f)*(travel*Sqrt(Max(0,1-grade*grade)));
        bool road=Chassis.Settle(gear,at,yaw,world,out var feet,out var orient,out float rough);
        if (!road || Abs(feet.Y-State.Feet.Y)>.86f+Abs(travel)*.48f ||
            Chassis.Blocked(gear,State,feet,orient,world,IsOrk))
        {
            strike=Max(strike,Min(1,(Speed+Abs(yawRate)*4)/10));
            speed=yawRate=0;
            State=State with {Velocity=Zero};
            Blocked=true;
            return road;
        }
        roughness=Ease(roughness,rough,11,dt);
        Heading=yaw;
        LeftMetres+=travel+gear.HalfGauge*delta;
        RightMetres+=travel-gear.HalfGauge*delta;
        State=new(feet,orient,Transform(UnitZ,orient)*speed);
        return true;
    }

    void Traverse(float dt)
    {
        Vector3 local=Transform(Sight,Quaternion.Conjugate(State.Rotation));
        float azimuth=Yaw(local), elevation=Asin(Math.Clamp(local.Y,-1,1));
        float azSpeed=IsOrk ? 106 : 63;
        Turret=Angle(Turret+Math.Clamp(Angle(azimuth-Turret),-azSpeed*Rad*dt,azSpeed*Rad*dt));
        Elevation=Change(Elevation,Math.Clamp(elevation,-7*Rad,26*Rad),46*Rad*dt);
        float stop=(IsOrk ? 9 : 5)*Rad;
        FixedYaw=Change(FixedYaw,Math.Clamp(azimuth,-stop,stop),29*Rad*dt);
        FixedPitch=Change(FixedPitch,Math.Clamp(elevation,-6*Rad,IsOrk ? 21*Rad : 14*Rad),34*Rad*dt);
        // Each sponson has its own physical stops. Continuous yaw wraps at the
        // stern. Pick the closer stop in that mount's frame, then slew to it.
        float MoveAuxiliary(float current,float low,float high)
        {
            float middle=(low+high)*.5f;
            float target=Math.Clamp(middle+Angle(Turret-middle),low,high);
            return Change(current,target,118*Rad*dt);
        }
        if (IsOrk)
        {
            PortYaw=MoveAuxiliary(PortYaw,-130*Rad,12*Rad);
            StarboardYaw=MoveAuxiliary(StarboardYaw,-12*Rad,130*Rad);
            if (Turret<-9*Rad && Turret>-164*Rad) FiringPort=true;
            if (Turret>9*Rad && Turret<164*Rad) FiringPort=false;
        }
        else
        {
            PortYaw=MoveAuxiliary(PortYaw,-PI*.5f,0);
            StarboardYaw=MoveAuxiliary(StarboardYaw,0,PI*.5f);
            PortLaser=MoveAuxiliary(PortLaser,-PI,30*Rad);
            StarboardLaser=MoveAuxiliary(StarboardLaser,-30*Rad,PI);
            ForeYaw=MoveAuxiliary(ForeYaw,-45*Rad,45*Rad);
        }
    }

    void Solve()
    {
        var gun=Hardpoints.Solution(this);
        mount=gun.index;
        Aim=Normalize(Transform(gun.axis,State.Rotation));
        Nose=State.Feet+Transform(gun.point,State.Rotation);
    }

    void Fire(float dt,bool press,bool reload,IFlightWorld world)
    {
        cannon.Tick(dt,false);
        siege.Tick(dt,false);
        secondary.Tick(dt,reload && Weapon==4);
        if (!press) { Active.Release(); return; }
        float tube=Weapon==4 ? 2.3f : IsOrk ? 5.9f : Fixed ? 1.22f : 8.4f;
        // A nose poking through a wall must never start a shot beyond that wall.
        Occluded=Obstructed(world,Nose-Aim*tube,Nose+Aim*.12f,.16f);
        if (Occluded || !Active.Consume()) return;
        float damage=Weapon switch { 4=>IsOrk ? 22 : 28,3=>175,_=>IsOrk ? 227 : 185 };
        float radius=Weapon switch { 4=>0,3=>6.5f,_=>IsOrk ? 5.2f : 4.25f };
        world.Fire(new Discharge(mount,Weapon,Nose,Aim,damage,radius));
        if (Weapon==4) lightAge=0;
        else if (Weapon==3) hullAge=0;
        else mainAge=0;
        punch=Weapon==4 ? Max(punch,.17f) : 1;
    }
}
