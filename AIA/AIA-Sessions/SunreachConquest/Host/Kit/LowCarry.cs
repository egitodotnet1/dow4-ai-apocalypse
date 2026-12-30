using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Sunreach;

// Presentation in the fitted Valkyrie's two files only. Start from the
// current rest clip on every frame. No target or firing code consults this
// visual pose. The original ready pose resumes en route to the exit.
internal static partial class RiflePose
{
    internal static void Cradle(PoseKey[] p,float blend,int row)
    {
        int n=p.Length;
        if((n!=19&&n!=23)||blend<=0||!float.IsFinite(blend))return;
        bool regular=n==23;
        var fit=GunFit.Read(n,0);
        var right=regular?new Arm(p,12,13,15):new Arm(p,5,7,9);
        var left=regular?new Arm(p,18,19,20):new Arm(p,6,8,10);
        var home=p[fit.Joint].Pivot;
        var up=Quaternion.Identity;
        var head=fit.Front(p);
        float accent=(row*3%7-3)/3f;
        // Keep the forward grip clear of the chin and the bayonet ahead
        // of the boot. Preserve a little of the real resting sway.
        Vector3 direction=regular?new(-.43f+.055f*accent,-.92f,.121f+.044f*accent)
                                 :new(.37f+.035f*accent,-.91f,.14f+.019f*accent);
        var end=Normalize(direction+.087f*(head-UnitZ*.58f));
        float ease=blend*blend*(3-2*blend);
        var q=Quaternion.Slerp(up,Swing(head,end),ease);
        Vector3 goal=regular?new Vector3(.173f,1.173f,.357f):new Vector3(-.156f,1.289f,.304f);
        goal+=.13f*(home-goal)+new Vector3(0,accent*.021f,0);
        var shift=Lerp(home,goal,ease)-Transform(home,q);
        for(int j=0;j<6;j++)
        {
            shift=right.Limit(q,shift,up,Zero);
            shift=left.Limit(q,shift,up,Zero);
        }
        for(int i=0;i<n;i++)
            if(Portion(n,i)==3)p[i]=Turn(p[i],q,shift);
        right.Solve(p,q,shift,up,Zero);
        left.Solve(p,q,shift,up,Zero);
        p[regular?22:0]=new(fit.End(p),p[fit.Joint].Turn);
    }
}
