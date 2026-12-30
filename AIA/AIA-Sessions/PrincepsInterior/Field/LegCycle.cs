using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Read the local gait of the selected unit, preserving the offset between
// its ankles, the rise of each foot and the bend of each knee. Match these
// to the leg lengths of the fitted player, without moving the camera or unit.
public readonly record struct LegCycle(Vector3 Right,Vector3 Left,Vector3 RightKnee,Vector3 LeftKnee)
{
    public bool Valid=>Right.LengthSquared() is >.009f and <4 && Left.LengthSquared() is >.009f and <4 &&
        DistanceSquared(Right,RightKnee) is >.0144f and <2 &&
        DistanceSquared(Left,LeftKnee) is >.0144f and <2 && DistanceSquared(Right,Left)>.005f;
    public static LegCycle At(LegCycle a,LegCycle b,float t)=>new(Lerp(a.Right,b.Right,t),Lerp(a.Left,b.Left,t),
        Lerp(a.RightKnee,b.RightKnee,t),Lerp(a.LeftKnee,b.LeftKnee,t));
}

public sealed partial class Runner
{
    LegCycle feet;
    float footAge,footMix;
    public float NativeStride=>Ease(footMix)*Sway*(1-Crouch)*(1-Slide)*(1-Mantle)*(1-DashWeight)*
        (1-Math.Clamp(Lift*6,0,1));
    public void ReleaseStep()
    {
        feet=default;
        footAge=footMix=0;
    }
    public void ReadStep(LegCycle pose,float dt)
    {
        if(!float.IsFinite(dt) || dt<0 || dt>.196f) { ReleaseStep();return; }
        if(dt==0)return;
        if(!pose.Valid)
        {
            footMix=Approach(footMix,0,dt*8);
            if(footMix<=0)ReleaseStep();
            return;
        }
        footAge=DistanceSquared(feet.Right,pose.Right)+DistanceSquared(feet.Left,pose.Left)<1e-7f?footAge+dt:0;
        feet=feet.Valid?LegCycle.At(feet,pose,1-MathF.Exp(-50*dt)):pose;
        bool active=footAge<.147f && GroundSpeed>.32f && Grounded && !Climbing;
        footMix=Approach(footMix,active?1:0,dt*(active?7.6f:10));
    }

    internal void StepPose(bool right,Vector3 heel,Vector3 forward,ref Vector3 ankle,ref Vector3 pole,ref Quaternion foot)
    {
        float weight=NativeStride;
        if(weight<=0 || !feet.Valid || forward.LengthSquared()<.001f)return;
        var live=right?feet.Right:feet.Left;
        var other=right?feet.Left:feet.Right;
        var knee=right?feet.RightKnee:feet.LeftKnee;
        float sign=right?1:-1;
        float extent=Math.Clamp(.5f*(live.Z-other.Z)*Model.Scale,-.41f,.41f);
        // Match the step to a human-sized shin. Cap side-crossing on strafes
        // where the squad faces its destination and the player stays on target.
        float up=Math.Clamp((live.Y-.188f)*.51f,0,.33f);
        var contact=heel+forward*extent;
        contact.X=sign*Math.Max(.054f,sign*contact.X);
        contact.Y+=up;
        contact.X+=Math.Clamp((live.X-sign*.21f)*.19f,-.028f,.028f);
        ankle=Lerp(ankle,contact,weight);
        float lead=Math.Clamp((knee.Z-live.Z)*Model.Scale,-.22f,.63f);
        var bend=new Vector3(.16f*sign+.14f*forward.X,.09f+up,1);
        pole=Lerp(pole,bend+forward*(.37f*lead),weight);
        var toe=Quaternion.CreateFromYawPitchRoll(.082f*sign+.19f*forward.X,
            .78f*Math.Clamp(up/.24f,0,1)*Math.Clamp(-extent*3,0,1),.11f*sign*up);
        foot=Quaternion.Slerp(foot,toe,weight);
    }
}
