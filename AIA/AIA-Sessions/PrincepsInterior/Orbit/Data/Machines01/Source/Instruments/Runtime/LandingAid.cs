using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

public enum PadAccess { None, Blocked, Clear }
public enum PadMode { None, Manual, Blocked, TooFast, Align, Matching, Settling, Secured }

public readonly record struct PadCue(PadMode Mode,Vector2 Nudge,float Gap,float YawError,
    float Drift,float Sink,bool Blocked,bool Overspeed,bool HasProjection,float Seconds,Vector2 Touchdown)
{
    public bool Assisted => Mode is PadMode.Matching or PadMode.Settling;
}

// A local pilot aid. No ownership lookup, input hook, flight tick, camera or
// physics writes. The host supplies only the selected, authorized landing pad.
public sealed class LandingAid
{
    public PadCue Cue {get;private set;}
    public bool Enabled {get;set;}=true;
    public void Clear()=>Cue=default;

    // Optional geometric check when authorizing the selected landing lane.
    // Helps reject an empty pad reached through an obstructed approach.
    public static bool ClearApproach(IFlight model,Dock pad,IFlightWorld scenery) =>
        AirSpace.Open(model,scenery,out var air) && air.Path(model.State,pad);

    static bool Neutral(in FlightStick s) =>
        s.Lift is >=-1 and <=-.25f && s.Forward==0 && s.Strafe==0 && s.Rudder==0 &&
        s.MouseYaw==0 && s.MousePitch==0 && !s.Fire && !s.Secondary && !s.Reload && !s.Boost;

    static Vector2 Pair(Vector3 value) => new(value.X,value.Z);

    public Command Trim(float dt,IFlight model,Command raw,PadAccess permission)
    {
        Cue=default;
        if (model==null || raw.Task!=Orders.Manual || permission is not (PadAccess.Clear or PadAccess.Blocked)
            || !(dt>0 && dt<=.12f)) return raw;
        var pad=raw.Target;
        var craft=model.State;
        if (!Sane(pad.Feet) || !Sane(pad.Velocity) || !Unit(pad.Rotation) ||
            !Sane(craft.Feet) || !Sane(craft.Velocity) || !Unit(craft.Rotation)) return raw;
        float heading,yaw,pitch,scale=1,extra=0;
        bool contact;
        if (model is Valkyrie ferry)
        {
            heading=ferry.Heading;yaw=ferry.SightYaw;pitch=ferry.Pitch;contact=ferry.Blocked;
        }
        else if (model is Rotorcraft fan)
        {
            heading=fan.Heading;yaw=fan.SightYaw;pitch=fan.Pitch;contact=fan.Blocked;
            scale=fan.Transport ? .913f : 1.08f;
            if(!fan.Transport)extra=7.35f;
        }
        else return raw;

        // Model.State is from before the current flight step. The host has
        // already advanced the carrier and supplied its new world position.
        Vector3 delta=craft.Feet-(pad.Feet-pad.Velocity*dt);
        Vector3 relative=craft.Velocity-pad.Velocity;
        float range=Flat(delta).Length(),gap=delta.Y;
        if (range>46 || gap is < -1 or >60) return raw;
        float target=Yaw(pad.Rotation);
        float angle=Angle(target-heading);
        float drift=Flat(relative).Length(),sink=-relative.Y;
        var right=Right(heading);var ahead=Forward(heading);
        var nudge=new Vector2(-Dot(delta,right),-Dot(delta,ahead));
        bool closed=permission!=PadAccess.Clear || !raw.RampClear || contact;
        bool fast=drift>10.5f || sink>15 || sink>2.65f && sink*sink>59*Max(0,gap-.14f)+8;
        bool aligned=Abs(angle)<1.16f && Abs(Angle(target-yaw))<1.29f;
        // Constant relative velocity at the present heading. Explicitly hide
        // the marker while hovering or when it lies beyond the near interval.
        var normal=Transform(UnitY,pad.Rotation);
        float closing=-Dot(relative,normal);
        float eta=closing>.25f ? Dot(delta,normal)/closing : 0;
        bool projection=eta>0 && eta<=3.5f && !craft.Landed;
        var miss=projection ? Pair(Transform(delta+relative*eta,Quaternion.Conjugate(pad.Rotation))) : default;
        bool near=range<=10 && gap is >=0 and <=28;
        bool trim=Enabled && !closed && !craft.Landed && near && aligned && !fast && Neutral(raw.Input);
        bool settle=range<.36f && drift<1.05f && Abs(angle)<.11f;
        bool parked=craft.Landed && range<.47f && Abs(gap)<.25f;
        PadMode mode=parked ? PadMode.Secured : closed ? PadMode.Blocked : fast ? PadMode.TooFast :
            !aligned ? PadMode.Align : !trim ? PadMode.Manual : settle ? PadMode.Settling : PadMode.Matching;
        Cue=new PadCue(mode,nudge,gap,angle,drift,sink,closed,fast,projection,projection ? eta : 0,miss);
        if (!trim) return raw;

        // Request the pad's own speed plus a limited closing velocity. Use
        // normal input axes so all inertia, blocking and touchdown checks stay
        // with the original controller. Yaw rate and levelling are restrained.
        float dyaw=Math.Clamp(Angle(target-yaw),-1.14f*dt,1.14f*dt);
        float dpitch=Math.Clamp(-pitch,-.81f*dt,.81f*dt);
        float aim=heading+Math.Clamp(Angle(yaw+dyaw-heading),-2*dt,2*dt)*.5f;
        var wanted=Flat(pad.Velocity)-Limit(Flat(delta)*1.94f,7.2f);
        float fore=Dot(wanted,Forward(aim))/scale,side=Dot(wanted,Right(aim))/scale;
        float speed=Flat(craft.Velocity).Length();
        float a=fore/(fore<0 ? 23 : 63);
        float b=side/(28-10*Math.Clamp(speed/99,0,1)+extra);
        float nose=(pitch+dpitch*.5f)*Min(1,1.5f*Max(0,a));
        float tilt=Max(0,fore)*Sin(nose);
        float reserve=settle ? 0 : Min(4.2f,.83f+range*.43f+drift*.12f);
        float descent=settle ? Min(7,1.85f+gap*.57f) : Math.Clamp((gap-reserve)*1.2f,0,7);
        float lift=Math.Clamp((pad.Velocity.Y-descent-tilt)/30,-.72f,.35f);
        // A modest descent request is needed to engage the original lock.
        if (settle && gap<.44f) lift=Min(lift,-.061f);
        var command=raw.Input with {Forward=Axis(a),Strafe=Axis(b),Lift=lift,MouseYaw=dyaw,MousePitch=dpitch};
        return raw with {Input=command};
    }
}
