using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Field;

internal readonly record struct LipRoute(Vector3 End,float Reach,float Cap,float Crest);

internal interface ILipRoute
{
    bool Lip(Vector3 feet,Vector3 heading,float height,float radius,float rise,out LipRoute route);
    bool ClearStep(Vector3 from,Vector3 to,float height);
    bool EdgeStep(Vector3 from,Vector3 delta,out Vector3 to,out float floor);
    void EdgeEnd();
}

public sealed partial class Runner
{
    bool OnLowerWalk(Vector3 delta)
    {
        if(Grounded||field is not ILipRoute scene||
           !scene.EdgeStep(Foot,delta,out var target,out var support))return false;
        Floor=support;
        Foot=target;
        return true;
    }

    internal bool AcrossLip {get;private set;}
    internal int LipLandings {get;private set;}
    internal int LipRetreats {get;private set;}
    float lipHold;
    bool retreat;
    void ResetLip()
    {
        if(!AcrossLip)return;
        AcrossLip=false;
        Grounded=true;
        vertical=0;
        Foot=climbFrom;
        Floor=Foot.Y;
        climb=0;
    }

    bool TryLip(Vector3 wish,float dt)
    {
        if(field is not ILipRoute scene)return false;
        if(!AcrossLip)
        {
            if(Climbing||buffer<=0||!Grounded||Loading||Dodging||skid>0||sharedFloor.HasValue||
               Suspended||wish.LengthSquared()<.64f)return false;
            var dir=Normalize(wish);
            float reach=Max(gait.Climb,1.265f*BodyScale);
            if(!scene.Lip(Foot,dir,1.82f*BodyScale,Radius,reach,out var step)||
               !Spend(Limits.JumpCost))return false;
            LastRise=step.Cap-Foot.Y;
            LastLip=step.Reach;
            LastClimb="over";
            MarkLip(dir,LastLip,step.Cap);
            float span=Distance(Foot,step.End);
            float duration=.348f+span*.121f+LastRise*.146f;
            StartLift(step.End,step.Crest,duration);
            Grounded=false;
            AcrossLip=true;
            retreat=false;
            lipHold=0;
            Vaults++;
        }
        // The three phases follow the tested sweeps. Both foot and camera
        // follow the deck's moving frame while the player is between cells.
        float remaining=ClampTime(climb+(retreat?dt:-dt));
        float s=1-remaining/climbLength;
        Vector3 next=Lerp(climbFrom,climbGoal,Ease(Unit((s-.321f)/.408f)));
        float h=climbFrom.Y+(ledgeCrest-climbFrom.Y)*Ease(Unit(s/.321f));
        next.Y=h+(climbGoal.Y-ledgeCrest)*Ease(Unit((s-.729f)/.271f));
        if(!scene.ClearStep(Foot,next,Height))
        {
            lipHold+=dt;
            if(lipHold>.14f&&!retreat){retreat=true;LipRetreats++;}
            return true;
        }
        Foot=next;
        Floor=Foot.Y;
        climb=remaining;
        lipHold=0;
        Run=Aim=0;
        Sway=Approach(Sway,0,dt*9);
        if(climb<=0||retreat&&climb>=climbLength)
        {
            Foot=retreat?climbFrom:climbGoal;
            Floor=Foot.Y;
            Grounded=true;
            AcrossLip=false;
            vertical=JumpLock=edgeJump=buffer=climb=0;
            AirCount=0;
            impact=1.065f;
            Odometer+=Distance(climbFrom,Foot);
            if(!retreat)LipLandings++;
        }
        return true;
        float ClampTime(float value)=>Math.Clamp(value,0,climbLength);
        static float Unit(float x)=>Math.Clamp(x,0,1);
    }
}
