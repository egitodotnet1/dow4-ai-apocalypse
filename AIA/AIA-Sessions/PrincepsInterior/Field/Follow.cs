using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public interface ISeatRay
{
    float ReachSeat(Vector3 eye,Vector3 direction,float distance,int unit,int member);
}

public sealed partial class Runner
{
    Vector3? sharedFloor;
    float slack;
    Vector3 lastAnchor,renderedFoot,derivedVelocity,reportedVelocity;
    bool haveReading,stepping;
    float sinceAnchor,interval,settle;
    public float LastOffset { get;private set; }
    public float GroundSpeed { get;private set; }

    // Velocity is an optional, read-only hint from the currently followed member.
    public void WalkingVelocity(Vector3 incoming)
    {
        incoming.Y=0;
        float squared=incoming.LengthSquared();
        if(!float.IsFinite(squared) || squared>14*14 || !sharedFloor.HasValue || slack<=0) return;
        reportedVelocity=incoming;
        haveReading=true;
    }
    // Smooth only the visual prediction. The order receiver and squad simulation remain authoritative.
    public void Attach(Vector3 feet,bool changing,float lead)
    {
        if(!float.IsFinite(feet.LengthSquared()+lead)) throw new InvalidOperationException("Lost unit anchor");
        if(!changing && sharedFloor.HasValue)
        {
            var delta=feet-sharedFloor.Value;
            delta.Y=0;
            float distance=delta.Length();
            // Count movement reported by the native simulation once, independently of prediction.
            if(distance<2.6f && distance>0) Odometer+=distance;
        }
        haveReading=false;
        if(changing || !sharedFloor.HasValue || slack<=0 || lead<=0 || DistanceSquared(feet,lastAnchor)>2.6f*2.6f)
        {
            sinceAnchor=interval=LastOffset=GroundSpeed=settle=0;
            stepping=false;
            derivedVelocity=reportedVelocity=Zero;
            lastAnchor=renderedFoot=feet;
        }
        sharedFloor=feet;slack=Math.Clamp(lead,0,.6f);
        if(changing)
        {
            Grounded=true;
            Foot=feet;
            Floor=feet.Y;
            Speed=Zero;
            vertical=skid=climb=trigger=buffer=0;
            burst=pendingDash=altitude=JumpLock=0;AirCount=0;
            Sway=impact=Landing=slideLean=lateralLean=0;
            Frame(0);
        }
    }

    // DW4 may publish several identical positions before the next movement tick. Integrate
    // between those observations, then spread the remaining error over subsequent frames.
    // The cap applies to the full camera correction, including input, velocity and drift.
    static Vector3 LimitPlanar(Vector3 vector,float limit)
    {
        vector.Y=0;
        float n=vector.LengthSquared();
        return n<=limit*limit?vector:vector*(limit/MathF.Sqrt(n));
    }
    Vector3 Reconcile(Vector3 at,float dt)
    {
        if(slack<=0) return Zero;
        sinceAnchor+=dt;
        var change=at-lastAnchor;
        change.Y=0;
        if(change.LengthSquared()>.000001f && sinceAnchor>.001f)
        {
            // A long pause is not the tick period. Do not carry it into the next start.
            float observed=sinceAnchor;
            if(observed>.16f)
            {
                float paceHint=haveReading?reportedVelocity.Length():0;
                observed=paceHint>.05f?Math.Clamp(change.Length()/paceHint,.01f,.12f):.0625f;
            }
            interval=interval<=0?observed:interval+.20f*(observed-interval);
            var velocity=LimitPlanar(change/sinceAnchor,12);
            derivedVelocity=Lerp(derivedVelocity,velocity,1-MathF.Exp(-24*sinceAnchor));
            lastAnchor=at;
            sinceAnchor=0;
        }
        if(sinceAnchor>Math.Clamp(interval*1.7f,.068f,.126f)) derivedVelocity*=MathF.Exp(-29*dt);
        bool still=haveReading && reportedVelocity.LengthSquared()<=.0004f;
        bool activeHint=haveReading && (!still || settle>0 || derivedVelocity.LengthSquared()<.1f);
        var feed=activeHint?reportedVelocity:derivedVelocity;
        bool stopped=sinceAnchor>Math.Clamp(interval*2.2f,.084f,.16f);
        if(stopped) feed=Zero;
        float pace=feed.Length();
        GroundSpeed=Approach(GroundSpeed,pace,dt*(settle>0?48:stopped?35:22));
        // A stop at 5.5 m/s can have a last 34 cm tick already on its way. Catch
        // that last update without extrapolating the old pace beyond the endpoint.
        // Settle once per release. Automatic squad motion keeps its normal filter.
        if(settle>0)
        {
            var error=renderedFoot-at;
            bool ahead=Dot(error,feed)>0 && pace>.1f;
            float k=ahead && settle>.155f?1.5f:29;
            return LimitPlanar(error*MathF.Exp(-dt*k),slack);
        }
        // Center the prediction window between reported positions. At low simulation rates leave
        // enough space on each side of the anchor for a full walking tick.
        float period=Math.Clamp(interval,.001f,.105f);
        float center=stopped?0:Math.Clamp(sinceAnchor-.5f*Math.Max(0,period-dt),-period*.5f,period*.5f);
        float reach=Math.Clamp(slack*.93f-.5f*period*pace,0,Math.Min(.165f,.51f*slack));
        var bias=LimitPlanar(Speed*.018f,reach);
        if(!Grounded || Dodging) bias*=.56f;
        if(stopped) bias*=.45f;
        var next=renderedFoot+feed*dt;
        bool slow=pace<.07f && Speed.LengthSquared()<.05f;
        float blend=1-MathF.Exp(-(slow?23:stopped?17:6.8f)*dt);
        var position=Lerp(next,at+bias+feed*center,blend);
        return LimitPlanar(position-at,slack);
    }

    void Follow(float dt,Input input)
    {
        if(!sharedFloor.HasValue || Climbing) return;
        bool driving=input.Side*input.Side+input.Ahead*input.Ahead>.01f ||
                     Dodging || skid>0 || !Grounded && CarriedOrder(out _);
        settle=driving?0:stepping?.21f:Math.Max(0,settle-dt);
        stepping=driving;
        var at=sharedFloor.Value;
        float lift=Lift;
        var difference=Reconcile(at,dt);
        var next=at+difference;
        float h=at.Y;
        if(difference.LengthSquared()>.0001f)
        {
            if(field.Ground(next,out var y) && MathF.Abs(y-at.Y)<.35f) h=y;
            else next=at;
        }
        Floor=h;
        Foot=new(next.X,h+lift,next.Z);
        // Advance the visible gait at display cadence. Advancing by one
        // discrete simulation stride in Attach made the head and hands snap
        // together on each 16 Hz battle update. Travel remains authoritative.
        if(slack>0 && Grounded && !Dodging && skid<=0 && GroundSpeed>.025f)
        {
            var delta=Foot-renderedFoot;
            delta.Y=0;
            float length=delta.Length();
            if(length<1.6f)StepPhase(length);
        }
        renderedFoot=Foot;
        var lead=next-at;
        LastOffset=MathF.Sqrt(lead.X*lead.X+lead.Z*lead.Z);
    }

    public void Seat(Vector3 eye,float range,bool side,int vehicle=-1,int member=-1,bool infantry=false)
    {
        if(!float.IsFinite(eye.LengthSquared()+range)) throw new InvalidOperationException("Lost seat");
        var lens=View;
        var arm=Transform(new Vector3(side?Math.Min(1.23f,range*.415f):0,range*(side?.196f:.295f),-range),lens.Rotation);
        if(infantry)
        {
            // Native pilots keep their own rig. Offset the view past the pack and the pauldrons.
            var rest=ShoulderRest;
            rest.Z-=Body==FrameClass.Marine?.12f:.26f;
            arm=Transform(rest,lens.Rotation);
        }
        if(!Shoulder) arm=Zero;
        float len=arm.Length();
        if(len>0)
        {
            var dir=arm/len;
            float available=vehicle>=0 && member>=0 && field is ISeatRay seat?
                seat.ReachSeat(eye,dir,len,vehicle,member):field.Reach(eye,dir,len,.095f);
            arm=dir*Math.Clamp(available-.04f,0,len);
            if(infantry && arm.Length()<len*.78f) arm=Zero;
        }
        View=new(eye+arm,lens.Rotation,Fov-Aim*32,arm.Length()>.48f);
    }
}
