using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Optional scene contract for a safe, two-stage climb. No missing surface is treated as an obstacle to vault.
public interface ITraverse
{
    bool Clearance(Vector3 from,Vector3 to,float height,float radius);
}

public enum FrameClass { Human, Augmented, Marine }

public readonly record struct Gait(float Walk,float Sprint,float GroundAcceleration,float AirAcceleration,
    float Braking,float JumpSpeed,float Climb,float Slide,float Scale)
{
    public static Gait For(FrameClass body)=>body switch
    {
        FrameClass.Human=>new(3.52f,5.85f,24,7.2f,29,4.18f,1.03f,6.34f,1),
        FrameClass.Augmented=>new(Footwork.Walk,Footwork.Sprint,
            Math.Min(Footwork.Acceleration,Footwork.MaxAcceleration),Footwork.Acceleration*Footwork.AirControl,
            32*Footwork.BrakingFriction,Footwork.Launch,1.33f,Footwork.Slide,1),
        FrameClass.Marine=>new(3.45f,6.06f,19,6.1f,24,4.24f,1.25f,6.32f,1.26f),
        _=>throw new ArgumentOutOfRangeException(nameof(body))
    };
}

public sealed partial class Runner
{
    public FrameClass Body {get;private set;}=FrameClass.Augmented;
    Gait gait=Gait.For(FrameClass.Augmented);
    bool heldLow;
    float skid,gripDelay,climb,climbLength;
    Vector3 shove,climbFrom,climbGoal;
    public float Slide=>Ease(slideLean);
    // A low slide keeps the departure bearing when forward is released.
    // Airborne input can turn it at the body's air acceleration. No height
    // or speed is written to a battle member. The game still validates the path.
    public bool CarriedOrder(out Vector3 heading)
    {
        heading=Zero;
        if(Climbing || Dodging || !float.IsFinite(Speed.LengthSquared()))return false;
        if(skid>0 && Grounded)heading=shove;
        else if(!Grounded && Speed.LengthSquared()>.36f)heading=Normalize(Speed);
        return float.IsFinite(heading.LengthSquared()) && heading.LengthSquared()>.99f;
    }
    public float Mantle=>climb>0?MathF.Sin(MathF.PI*(1-climb/climbLength)):0;
    public int Slides { get;private set; }
    public int Climbs { get;private set; }
    public bool Climbing=>climb>0;
    public float BodyScale=>gait.Scale;
    public void Fit(FrameClass body)
    {
        if(Body!=body) Adapt(body);
        Body=body;
        gait=Gait.For(body);
        Frame(0);
    }
    void ResetMotion()
    {
        impact=Landing=slideLean=lateralLean=0;
        edgeJump=burst=pendingDash=JumpLock=0;
        dashHeld=true;
        heldLow=true;
        skid=0;
        if(Climbing)
        {
            Foot=climbFrom;
            Floor=Foot.Y;
            climb=0;
        }
    }
    bool BeginClimb(Vector3 direction)
    {
        if(sharedFloor.HasValue || field is not ITraverse scene || direction.LengthSquared()<.65f || !Grounded) return false;
        direction=Normalize(direction);
        Vector3 source=Foot;
        bool wall=false;
        for(int i=1;i<=9;i++)
        {
            var next=source+direction*(.1575f*i);
            if(!field.Ground(next,out float h) || !float.IsFinite(h)) { wall=true; continue; }
            float rise=h-source.Y;
            if(rise>Limits.Step) wall=true;
            if(!wall || rise<=Limits.Step || rise>gait.Climb) continue;
            var landing=next+direction*.267f;
            if(!field.Ground(landing,out float y) || Math.Abs(y-h)>.145f || y-source.Y>gait.Climb) continue;
            landing.Y=y;
            var top=source+UnitY*(Math.Max(y,h)-source.Y+.07f);
            float height=1.82f*gait.Scale;
            if(!scene.Clearance(source,top,height,.208f) ||
               !scene.Clearance(top,landing+UnitY*.074f,height,.208f) ||
               !scene.Clearance(landing,landing,height,.215f)) continue;
            if(!Spend(Limits.JumpCost)) return false;
            LastClimb="up";
            LastLip=.1575f*i;LastRise=h-source.Y;
            MarkLip(direction,LastLip,h);
            StartLift(landing,Math.Max(h,y)+.074f,.296f+rise*.166f);
            return true;
        }
        return Vault(direction,scene);
    }

    void LiftOver(float dt)
    {
        climb=Math.Max(0,climb-dt);
        if(climb<=0)
        {
            if(!field.Ground(climbGoal,out float y) || !float.IsFinite(y) ||
               Math.Abs(y-climbGoal.Y)>.15f) climbGoal=climbFrom;
            Foot=climbGoal;
            Grounded=true;
            Floor=Foot.Y;
            impact=1.065f;
            Odometer+=Distance(climbFrom,climbGoal);
            return;
        }
        float t=1-climb/climbLength;
        Foot=Lerp(climbFrom,climbGoal,Ease(Math.Clamp((t-.41f)/.41f,0,1)));
        float h=climbFrom.Y+(ledgeCrest-climbFrom.Y)*Ease(Math.Clamp((t-.10f)/.31f,0,1));
        h+=(climbGoal.Y-ledgeCrest)*Ease(Math.Clamp((t-.82f)/.18f,0,1));
        Foot=new(Foot.X,h,Foot.Z);
        Floor=h;
        Sway=Approach(Sway,0,dt*9);
        Run=Aim=0;
    }

    void Skid(Input input,Vector3 wish,float dt)
    {
        gripDelay=Math.Max(0,gripDelay-dt);
        if(!heldLow && input.Low && Grounded && gripDelay<=0 && Run>.59f &&
           Speed.Length()>gait.Walk && wish.LengthSquared()>.15f && !Loading && Spend(Limits.SlideCost))
        {
            shove=Normalize(Speed);
            skid=.635f;
            gripDelay=1.08f;
            Slides++;
        }
        heldLow=input.Low;
        skid=Math.Max(0,skid-dt);
        if(!Grounded || !input.Low || Speed.Length()<.4f) skid=0;
        if(skid>0 && wish.LengthSquared()>.01f)
        {
            var blend=Lerp(shove,wish,dt*.98f);
            if(blend.LengthSquared()>.1f) shove=Normalize(blend);
        }
    }
}
