using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Only the measured, unmodified Chimera. See chimera.hold-61a04263e8.json.
// This child coordinate system is level even when the vehicle pitches and turns.
public sealed class Bay:IField
{
    public static readonly Vector3 Deck=new(-.55f,.88f,-2.35f);
    public static readonly Vector3 ForwardPost=new(-1.017f,0,1.752f);
    public static readonly Quaternion SentryFacing=Quaternion.CreateFromAxisAngle(UnitY,90*Runner.Rad);
    // Centre of the forward port strap's horizontal grip. The rider faces the aisle.
    public const float GrabRadius=.0165f;
    public static readonly Vector3 RailGrip=new(-1.017f,1.44f,1.179f);
    public static readonly Quaternion GloveTurn=Quaternion.CreateFromAxisAngle(UnitX,.29f)*
        Quaternion.CreateFromYawPitchRoll(-MathF.PI/2,0,MathF.PI);
    public static readonly Vector3 GloveCentre=new(-.043f,-.076f,.017f);
    public static readonly Vector3 Wrist=Transform(RailGrip-ForwardPost,Quaternion.Conjugate(SentryFacing))-
        Transform(GloveCentre,GloveTurn);
    public static readonly Vector3 Entry=new(.02f,0,-1.70f);
    public static readonly Vector3 MinHull=new(-2.22f,.82f,-5.15f);
    public static readonly Vector3 MaxHull=new(1.12f,2.85f,.45f);
    public const float Wall=1.58f,Front=2.11f,Ceiling=1.839f;
    // Shoulder clearance stays outside the seat frames, carry rails and the sentry.
    public const float HalfPath=.512f,PathEnd=1.805f;
    public static bool HasRoom(string key)=>key=="unit_am_chimera";
    public bool Ground(Vector3 probe,out float y)
    {
        y=0;
        return float.IsFinite(probe.LengthSquared()) && Math.Abs(probe.X)<=HalfPath &&
               Math.Abs(probe.Z)<=PathEnd && (probe.X>-.28f || probe.Z<1.16f);
    }
    // Slide the camera along the low roof before solving the remaining arm.
    // Losing a few centimetres over the helmet must not retract the entire boom.
    public static Vector3 ConfineCamera(Vector3 start,Vector3 offset)
    {
        const float padding=.165f;
        var end=start+offset;
        end.Y=Math.Clamp(end.Y,padding,Ceiling-padding);
        end.X=Math.Clamp(end.X,-.927f+padding,.927f-padding);
        end.Z=Math.Clamp(end.Z,-Front+padding,Front-padding);
        return end-start;
    }
    public float Reach(Vector3 start,Vector3 unit,float max,float radius)
    {
        if(!float.IsFinite(start.LengthSquared()+unit.LengthSquared()+radius+max) || max<0 || radius<0)return 0;
        float limit=max;
        void Plane(float separation,float speed)
        {
            if(speed>1e-6f)limit=Math.Min(limit,Math.Max(0,(separation-radius)/speed));
        }
        Plane(Front-start.Z,unit.Z);Plane(Front+start.Z,-unit.Z);
        Plane(Ceiling-start.Y,unit.Y);Plane(start.Y,-unit.Y);
        Plane(.927f-start.X,unit.X);Plane(.927f+start.X,-unit.X);
        // Avoid a chase view through the visible crewman beside the forward hatch.
        float x=start.X-ForwardPost.X,z=start.Z-ForwardPost.Z;
        float velocity=unit.X*unit.X+unit.Z*unit.Z;
        float towards=-(x*unit.X+z*unit.Z);
        float d=.44f+radius;
        float discriminant=towards*towards-velocity*(x*x+z*z-d*d);
        if(velocity>1e-6f && towards>0 && discriminant>=0)
            limit=Math.Min(limit,Math.Max(0,(towards-MathF.Sqrt(discriminant))/velocity));
        return limit;
    }
    public static Lens Aboard(Lens view,Vector3 origin,Quaternion rotation)
    {
        if(!float.IsFinite(origin.LengthSquared()+rotation.LengthSquared()) ||
           Math.Abs(rotation.LengthSquared()-1)>.02f) throw new ArgumentException("Untracked carrier");
        rotation=Quaternion.Normalize(rotation);
        return view with{Position=origin+Transform(Deck+view.Position,rotation),Rotation=rotation*view.Rotation};
    }
    public static Input Interior(Input raw)=>new(Side:raw.Side*.69f,Ahead:raw.Ahead*.69f,Yaw:raw.Yaw,
        Pitch:raw.Pitch,Mode:raw.Mode,Low:raw.Low,Slow:true);
}

public sealed partial class Runner
{
    public void SafeStow(bool observer=false)
    {
        Shoulder=observer;
        modeBlend=observer?1:0;
        // Keep the other passenger's rifle slung as well.
        Equipped=false;
        Held=Aim=Kick=trigger=0;
        Frame(0);
    }
    public void DeckView(Lens world)
    {
        if(!float.IsFinite(world.Position.LengthSquared()+world.Rotation.LengthSquared()+world.Fov))
            throw new ArgumentException("Untracked deck");
        View=world;
    }
}
