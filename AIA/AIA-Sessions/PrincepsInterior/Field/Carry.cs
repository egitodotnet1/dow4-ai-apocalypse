using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class Runner
{
    // Keep the wrist in frame when moving the stock down and across the body.
    // Work in first-person camera coordinates so changing FOV does not alter
    // the hook in the elbow or break the contact point on the fore-end.
    void ShoulderPort(ref Vector3 at,Quaternion turn,Quaternion aim,Vector3 eye,float fold)
    {
        float hold=Ease(Run)*(1-fold)*(1-modeBlend)*(1-Mantle)*(1-DashWeight);
        if(hold<=0)return;
        var wrist=Transform(at+Transform(ShoulderGrip.Fore(Gun),turn)-eye,Quaternion.Inverse(aim));
        float tangent=MathF.Tan(.5f*View.Fov*Rad);
        float below=-wrist.Y-.80f*tangent*wrist.Z;
        const float blend=.016f;
        float offset=.5f*(below+MathF.Sqrt(below*below+blend*blend));
        float dz=Math.Min(.132f,.74f*offset);
        float lift=Math.Min(.115f,offset-.80f*tangent*dz);
        at+=Transform(new Vector3(-.012f*hold,lift,dz)*hold,aim);
    }

    float CarryRaise=>.57f*Footwork.CarryAcross(Run)+.43f*Footwork.CarryDown(Run);

    // Fit the temporal path of the rear sight from the recorded first-person
    // move. Solve translation in the aiming frame. Keep the actual rifle,
    // wrist offsets, barrel length and rotation in physical space.
    Vector3 MatchRearSight(Vector3 eye,Quaternion aim,Vector3 grip,Quaternion turn)
    {
        if(Gun is not (Weapon.Sniper or Weapon.Plasma or Weapon.Lasgun))return Zero;
        float level=1-Ease(Math.Clamp((Math.Abs(Pitch)-14)/29,0,1));
        float weight=level*(1-Ease(Math.Max(Crouch,Math.Max(Mantle,Math.Max(Obstruction,DashWeight)))))
            *(1-Ease(modeBlend));
        if(weight<.0001f)return Zero;
        float x=Footwork.CarryAcross(Run),y=Footwork.CarryDown(Run);
        Vector3 rear=Gun switch
        {
            Weapon.Lasgun=>new(0,.217f,.111f),
            Weapon.Plasma=>new(0,.28f,.187f),
            _=>new(.00016f,.205f,-.032f+.126f*x)
        };
        var front=grip+Transform(rear,turn);
        var local=Transform(front-eye,Quaternion.Conjugate(aim));
        if(local.Z<.119f)return Zero;
        float width=(Footwork.HipX-.5f+(Footwork.RunX-Footwork.HipX)*x)*(1-Footwork.AimAcross(Aim));
        float height=(.5f-Footwork.HipY+(Footwork.HipY-Footwork.RunY)*y)*(1-Footwork.AimUp(Aim));
        float fov=Math.Min(View.Fov,Footwork.VerticalFov169+4.3f);
        float scale=2*local.Z*MathF.Tan(fov*Rad*.5f);
        var delta=new Vector3(width*scale*(1918f/1026)-local.X,height*scale-local.Y,0);
        // Arm reach and receiver clearance take priority at extreme FOV.
        float xMax=Gun==Weapon.Sniper?.044f:.074f;
        delta.X=Math.Clamp(delta.X,-xMax,xMax);
        delta.Y=Math.Clamp(delta.Y,-.066f,.062f);
        if(Gun==Weapon.Sniper && Aim>.38f)weight*=1-Ease(Math.Clamp((Aim-.38f)/.40f,0,1));
        return Transform(delta*weight,aim);
    }
}
