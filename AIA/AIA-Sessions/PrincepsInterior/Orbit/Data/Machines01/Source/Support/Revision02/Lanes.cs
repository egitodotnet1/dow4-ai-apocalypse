using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

// One current, host-verified, visible enemy contact. Key 0 may be a real entity.
// A null contact means the crew may move but may not request an AI shot.
public readonly record struct MarkedTarget(int Key,Vector3 Point,Vector3 Velocity=default)
{
    public bool Valid => Key>=0 && Sane(Point) && Sane(Velocity) && Velocity.LengthSquared()<250*250;
    internal Vector3 Ahead(float dt) => Point + Velocity*Math.Clamp(Safe(dt),0,.12f);
}

public readonly record struct FireCaps(float Gun,float Rocket,float Heavy,float Siege,float Bolter)
{
    public static FireCaps Standard => new(315,420,510,255,225);
    public float For(int id)
    {
        float cap=id switch { 0=>Gun,1=>Rocket,2=>Heavy,3=>Siege,4=>Bolter,_=>0 };
        return float.IsFinite(cap) && cap>0 ? cap : 0;
    }
}

public interface IShotLane
{
    // A pure predicate. Expected once before a trigger and again at the actual
    // muzzle. Reacquire the current owner, seat and contact. Check the nearest
    // impact, intervening bodies, friendly splash and protected occupants.
    bool Allow(in Discharge shot,float reach);
}

public enum ShotBlock { None, Closed, Invalid, Target, Range, OffAxis, FriendlyOrObstructed }

public sealed class ShotWorld : IFlightWorld, IRoad
{
    readonly IFlightWorld world;
    readonly IShotLane lane;
    readonly IRoad road;
    public FireCaps Caps { get; }
    public bool Open { get; private set; }
    public bool Manual { get; private set; }
    public MarkedTarget? Target { get; private set; }
    public int Allowed { get; private set; }
    public int Denied { get; private set; }
    public int Held { get; private set; }
    public int LastRocket { get; private set; }
    public ShotBlock Last { get; private set; }
    bool dispatch;
    float aimTime;

    public ShotWorld(IFlightWorld world,IShotLane lane,FireCaps? caps=null,IRoad road=null)
    {
        this.world=world ?? throw new ArgumentNullException(nameof(world));
        this.lane=lane ?? throw new ArgumentNullException(nameof(lane));
        this.road=road ?? world as IRoad;
        Caps=caps ?? FireCaps.Standard;
    }

    // Bracket exactly one physics tick. Do not carry a sighting across a fog,
    // driver, RTS or team change. The host may still refuse damage after Allow.
    public void Begin(bool manual,MarkedTarget? target=null,float prediction=0)
    {
        if (Open || dispatch) throw new InvalidOperationException("Close the previous vehicle tick first");
        Manual=manual;
        Target=target is { Valid:true } ? target : null;
        aimTime=Math.Clamp(Safe(prediction),0,.12f);
        Last=ShotBlock.None;
        Open=true;
    }

    public void End()
    {
        Open=Manual=false;
        Target=null;
        aimTime=0;
    }

    public float Height(float x,float z) => world.Height(x,z);
    public float Sweep(Vector3 p,Vector3 axis,float range,float radius) => world.Sweep(p,axis,range,radius);
    public bool Passable(float x,float z,float radius) => road==null || road.Passable(x,z,radius);

    bool Free(in Discharge shot)
    {
        float cap=Caps.For(shot.Weapon);
        if (Open && !dispatch && cap>0 && (Manual || Target.HasValue) && lane.Allow(in shot,cap)) return true;
        Held++;
        return false;
    }

    // Magazine.Consume accepts the last 10 microseconds of a cycle.
    // Cover that tolerance and float rounding across flight substeps.
    // Screening a fraction early can only withhold fire. The magazine
    // and the second gate still decide whether a shot can leave the gun.
    static bool Due(float remaining,float dt)
        => remaining<=Math.Clamp(Safe(dt),0,.12f)+.00002f;

    // Screening an obstruction before the trigger avoids wasting magazines
    // into a friendly hull. A last-instant change is still checked in Fire.
    public Drive Screen(Tank tank,Drive input,float dt)
    {
        if (!input.Fire) return input;
        int id=input.Weapon==4 ? 4 : input.Weapon==3 && !tank.IsOrk ? 3 : 2;
        // The current muzzle belongs to the old weapon for the entire
        // preflight check. Let the new one traverse before the first shot.
        if (id!=tank.Weapon) return input with {Fire=false};
        if (!Due(tank.ReadyIn,dt)) return input;
        float hp=id==4 ? tank.IsOrk ? 22 : 28 : id==3 ? 175 : tank.IsOrk ? 227 : 185;
        float splash=id==4 ? 0 : id==3 ? 6.5f : tank.IsOrk ? 5.2f : 4.25f;
        var shot=new Discharge(Hardpoints.Solution(tank).index,id,tank.Nose,tank.Aim,hp,splash);
        return input with { Fire=Free(in shot) };
    }

    public Command Screen(in AirSight sight,Command cmd,float dt)
    {
        var s=cmd.Input;
        if (cmd.Task!=Orders.Manual || !(s.Fire || s.Secondary)) return cmd;
        float yaw=sight.Yaw+Safe(s.MouseYaw)+Axis(s.Rudder)*1.61f*Math.Clamp(Safe(dt),0,.12f);
        float pitch=Math.Clamp(sight.Pitch+Safe(s.MousePitch),-1.22f,1.11f);
        var aim=Forward(yaw)*Cos(pitch)+UnitY*Sin(pitch);
        if (s.Fire && Due(sight.GunReady,dt))
        {
            var shot=new Discharge(0,0,sight.Nose,aim,sight.GunDamage,0);
            s=s with {Fire=Free(in shot)};
        }
        if (s.Secondary && Due(sight.RocketReady,dt))
        {
            var axis=Normalize(sight.Nose+sight.Convergence*aim-sight.NextRocket);
            var shot=new Discharge(sight.Pod,1,sight.NextRocket,axis,sight.PodDamage,sight.PodRadius);
            s=s with {Secondary=Free(in shot)};
        }
        return cmd with {Input=s};
    }

    public void Fire(Discharge shot)
    {
        if (dispatch || !Open) { Refuse(ShotBlock.Closed);return; }
        if (shot.Weapon==1 && shot.Mount is 1 or 2) LastRocket=shot.Mount;
        float cap=Caps.For(shot.Weapon);
        if (cap<=0 || !Sane(shot.Origin) || !(Abs(shot.Axis.LengthSquared()-1)<.0002f) ||
            !(shot.Radius>=0 && shot.Radius<=64) || !float.IsFinite(shot.Damage) || shot.Damage<=0)
        {
            Refuse(ShotBlock.Invalid);return;
        }
        if (!Manual)
        {
            if (Target is not MarkedTarget t) { Refuse(ShotBlock.Target);return; }
            if (!InRange(shot.Origin,t.Point,cap,shot.Radius)) { Refuse(ShotBlock.Range);return; }
            var diff=t.Ahead(aimTime)-shot.Origin;
            float reach=Dot(diff,shot.Axis);
            // The pods are canted to meet at 185 m. The test is for the actual
            // pod ray and the local splash, never just the cockpit crosshair.
            float radius=Max(1.45f,shot.Radius*.94f);
            if (reach<=0 || reach>cap || (diff-shot.Axis*reach).LengthSquared()>radius*radius)
            {
                Refuse(ShotBlock.OffAxis);return;
            }
        }
        dispatch=true;
        try
        {
            if (!lane.Allow(in shot,cap) || !Open) { Refuse(ShotBlock.FriendlyOrObstructed);return; }
            world.Fire(shot);
            Allowed++;
            Last=ShotBlock.None;
        }
        finally { dispatch=false; }
    }

    void Refuse(ShotBlock reason) { Denied++;Last=reason; }

    internal static bool InRange(Vector3 from,Vector3 to,float cap,float splash)
    {
        float d=DistanceSquared(from,to), near=splash>0 ? 12+splash : 2;
        return d>=near*near && d<=cap*cap;
    }

    // Test one occupied sphere against the shot capsule and splash at the
    // nearest confirmed impact. The caller still checks swept or irregular hulls.
    public static bool Clear(in Discharge shot,float impact,Vector3 centre,float radius,float margin=.22f)
    {
        if (!Sane(centre) || !Sane(shot.Origin) || !(Abs(shot.Axis.LengthSquared()-1)<.0002f) ||
            !float.IsFinite(impact+radius+margin+shot.Radius) || impact<=0 || radius<0 ||
            margin<0 || shot.Radius<0) return false;
        var delta=centre-shot.Origin;
        float t=Math.Clamp(Dot(delta,shot.Axis),0,impact);
        float line=radius+margin, blast=line+shot.Radius;
        return (delta-shot.Axis*t).LengthSquared()>line*line &&
               (delta-shot.Axis*impact).LengthSquared()>blast*blast;
    }
}
