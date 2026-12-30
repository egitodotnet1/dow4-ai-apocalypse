using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Carry the motion of a rendered infantryman into view space. Use both wrists,
// so a turn of the barrel is distinct from lifting the whole rifle. Measurements
// are in the model's axes, after the game has animated and scaled the joints.
public readonly record struct Hands(Vector3 Rear,Vector3 Front,Vector3 Chest=default)
{
    public bool Valid
    {
        get
        {
            float separation=DistanceSquared(Rear,Front);
            return separation is >.005f and <1.52f && Rear.LengthSquared() is >.12f and <13 &&
                   Front.LengthSquared() is >.12f and <13 && Chest.LengthSquared()<13;
        }
    }
    public static Hands Mix(Hands a,Hands b,float t)=>new(Lerp(a.Rear,b.Rear,t),Lerp(a.Front,b.Front,t),Lerp(a.Chest,b.Chest,t));
}

public sealed class ArmSwing
{
    Hands home,last,pose;
    float stale;
    bool live;
    public Vector3 Torso {get;private set;}
    public Vector3 Translation {get;private set;}
    public Vector3 Angles {get;private set;}
    public float Mix {get;private set;}

    public void Clear()
    {
        live=false;
        stale=Mix=0;
        Torso=Translation=Angles=Zero;
    }

    public void Sample(float dt,Hands now)
    {
        if(!float.IsFinite(dt) || dt<0 || dt>.196f) { Clear();return; }
        if(dt<=0)return;
        if(!now.Valid)
        {
            Mix=Math.Max(0,Mix-9*dt);
            if(Mix<=0)Clear();
            return;
        }
        if(!live)
        {
            home=last=pose=now;
            live=true;
            return;
        }
        float delta=DistanceSquared(now.Rear,last.Rear)+DistanceSquared(now.Front,last.Front);
        stale=delta<1e-9f?stale+dt:0;
        last=now;
        if(delta>.355f)
        {
            // Animator cuts, an LOD switch or another gun: rebase without a snap.
            home=pose=now;
        }
        Mix=Math.Clamp(Mix+(stale<.165f?7:-6)*dt,0,1);
        float blend=1-MathF.Exp(-31*dt);
        pose=Hands.Mix(pose,now,blend);
        home=Hands.Mix(home,pose,1-MathF.Exp(-4.1f*dt));
        var rear=pose.Rear-home.Rear;
        var front=pose.Front-home.Front;
        var spacing=Math.Clamp(Distance(home.Front,home.Rear),.205f,.845f);
        var deltaLine=(front-rear)/spacing;
        var offset=Lerp(rear,front,.28f);
        var twist=new Vector3(deltaLine.X,-deltaLine.Y,-rear.X*1.26f+.34f*deltaLine.Z);
        // A continuous limit preserves subtle motions and avoids a mechanical stop.
        static float Soft(float amount,float limit)=>limit*MathF.Tanh(amount/limit);
        var aim=new Vector3(Soft(twist.X,.120f),Soft(twist.Y,.106f),Soft(twist.Z,.142f));
        var local=new Vector3(Soft(offset.X,.052f),Soft(offset.Y,.052f),Soft(offset.Z,.058f));
        float ease=1-MathF.Exp(-25*dt);
        Angles=Lerp(Angles,aim,ease);
        Translation=Lerp(Translation,local,ease);
        var step=pose.Chest-home.Chest;
        Torso=Lerp(Torso,new Vector3(Soft(step.X,.052f),Soft(step.Y,.056f),Soft(step.Z,.048f)),ease);
    }
}

public sealed partial class Runner
{
    public readonly ArmSwing UnitHands=new();

    // Keep the optical centre still under magnification. The native motion and
    // the service pose share one grip frame and neither rotates the aiming ray.
    float SwingWeight
    {
        get
        {
            float braced=1-Ease(Math.Max(Aim,Math.Max(Obstruction,Math.Max(Mantle,DashWeight))));
            float work=Gun switch {
                Weapon.Sniper=>ActionParts.Raise,
                Weapon.Lasgun or Weapon.Plasma=>CellPose.Show,
                Weapon.Bolter=>BoltReload.Present(ServicePose),
                _=>0
            };
            float vertical=1-.92f*Ease(Math.Clamp((Math.Abs(Pitch)-29f)/38f,0,1));
            return braced*vertical*BobAmount*(1-.97f*work)*(1-.74f*Slide)*Ease(Held);
        }
    }
    public float HandWeight=>UnitHands.Mix*SwingWeight;

    void CarryMotion(ref Vector3 at,ref Quaternion turn,Quaternion frame)
    {
        float weight=SwingWeight;
        if(weight<1e-5f)return;
        // The short eye relief on the long rifle magnifies a wrist translation.
        // Keep the gait frequency of the source and scale by the receiver.
        float amount=Gun==Weapon.Sniper
            ?.34f+.30f*Sway+.32f*Run
            :.40f+.47f*Sway+.36f*Run;
        var shift=UnitHands.Translation*amount;
        var angle=UnitHands.Angles*amount;
        if(UnitHands.Mix<1)
        {
            // Free walk and stripped rigs have no reliable hand transforms.
            // Roll over each planted boot, then let the stock settle behind it.
            float drift=MathF.Sin(Stride-.44f)*Sway;
            float lift=MathF.Sin(2*Stride-.52f)*Sway;
            float breath=MathF.Sin(Age*1.72f-.81f)*(1-Sway);
            float arc=.69f+.53f*Run;
            var swing=new Vector3(.014f*drift,.009f*lift+.0023f*breath,
                .006f*MathF.Cos(2*Stride-.67f)*Sway)*arc;
            var roll=new Vector3(.030f*drift,-.022f*lift-.006f*breath,
                .044f*MathF.Sin(Stride+.38f)*Sway)*arc;
            shift=Lerp(swing,shift,UnitHands.Mix);
            angle=Lerp(roll,angle,UnitHands.Mix);
        }
        at+=Transform(shift*weight,frame);
        angle*=weight;
        turn=Quaternion.Normalize(turn*Quaternion.CreateFromYawPitchRoll(angle.X,angle.Y,angle.Z));
    }
}
