using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Private Sunreach extension. Crossing a moving threshold does not create a new gun,
// reset the bolt, interrupt a reload, restock a magazine, or change the player's kit.
public sealed partial class Runner
{
    internal float Rise=>vertical;
    internal bool AllowLedges;
    internal bool Suspended {get;private set;}
    internal float LastTouchdown {get;private set;}
    internal float Inflation {get;private set;}
    internal bool Parachute {get;private set;}
    internal float ExitTime {get;private set;}=-20;
    internal float LandTime {get;private set;}=-20;
    internal float DropKey {get;private set;}
    internal float GroundAge=>Age-LandTime;
    internal float AirWeight
    {
        get
        {
            float w=Math.Clamp(Suspended?(Age-ExitTime)*4.4f:1-GroundAge*2.26f,0,1);
            return w*w*(3-2*w);
        }
    }
    internal void Fold()
    {
        if(Suspended)LandTime=Age;
        Suspended=Parachute=false;
        Inflation=0;
    }

    internal bool OpenCanopy()
    {
        if(!Suspended||Grounded||Parachute)return false;
        Parachute=true;
        return true;
    }
    internal void Crossing(Vector3 foot,float floor,float newHeading,Vector3 velocity,bool inAir)
    {
        if(!float.IsFinite(foot.LengthSquared()+floor+newHeading+velocity.LengthSquared())||foot.Y<floor-.24f)
            throw new ArgumentException("Invalid support frame");
        ResetLip();
        float turn=(newHeading-Heading)*Rad;
        var yaw=Quaternion.CreateFromAxisAngle(UnitY,turn);
        shove=Transform(shove,yaw);
        DashHeading=Transform(DashHeading,yaw);
        Heading=MathF.IEEERemainder(newHeading,360);
        Speed=new(velocity.X,0,velocity.Z);
        Floor=floor;
        Grounded=!inAir;
        Foot=new(foot.X,inAir?Math.Max(foot.Y,floor):floor,foot.Z);
        vertical=inAir?velocity.Y:0;
        climb=buffer=edgeJump=0;
        climbPress=Zero;
        if(!inAir)
        {
            JumpLock=0;
            AirCount=0;
            altitude=0;
        }
        Frame(0);
    }

    internal void FreeDrop(Vector3 velocity,float yaw,float floor,Vector3 worldPoint)
    {
        Crossing(worldPoint,floor,yaw,velocity,true);
        Fold();
        LastTouchdown=0;
        ExitTime=Age;
        LandTime=-20;
        DropKey=0;
        Suspended=true;
        burst=pendingDash=skid=JumpLock=0;
        AirCount=Limits.Jumps;
    }

    // Fixed at the runner's simulation frequency. Preserve the departure velocity
    // and bleed it off as the risers tighten. There is no teleport on deployment.
    void AirSteer(Vector3 wish,float dt)
    {
        Inflation=Approach(Inflation,Parachute?1:0,dt/.72f);
        float canopy=Inflation*Inflation*(3-2*Inflation);
        float close=Math.Clamp(1-(Foot.Y-Floor)/7f,0,1);
        // Match the three phases of the source clip to the actual drop. There
        // is no wrap, even on a long flight or an early deployment.
        float goal=Parachute?38+27*canopy+15*close:Math.Min(38,(Age-ExitTime)*30);
        DropKey=Approach(DropKey,Math.Max(goal,DropKey),dt*42);
        var wind=new Vector3(.62f,0,-.53f)*canopy;
        var wanted=wind+wish*(4.7f+canopy*4.5f);
        Speed=Lerp(Speed,wanted,1-MathF.Exp(-dt*(.33f+canopy*2.27f)));
        float terminal=56f-50.7f*canopy;
        if(vertical<-terminal)
            vertical=Math.Min(-terminal,vertical+dt*(Gravity+12f+canopy*33f));
        vertical=Math.Max(vertical,-57f);
        JumpLock=0;
    }
}

internal interface ISupport : IField,IObstacle,ITraverse {}
internal interface IOutdoor : ISupport {}
