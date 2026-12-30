using System;
using System.Numerics;
using Princeps.Transit;
using static System.Numerics.Vector3;

namespace Princeps.Ground;

// Private optical timing. The pre-shot sample follows the working barrel.
// After the physical weapon releases, only the two metal layers can recoil.
internal sealed class BoreMoment
{
    int last,live;
    Vector3 origin,axis,up;
    bool first;

    double lastRead=double.NaN;
    float nearest=float.PositiveInfinity;
    float slowStep;

    // At 15 Hz the entire 66.5 ms rise can lie between display updates.
    // Only when this lock already showed slow display intervals, hold one
    // metered pre-trigger key. Leave normally timed exposures untouched.
    float Windup(double time,float remaining)
    {
        double delta=time-lastRead;
        if(delta>=.0599&&delta<.121)
            slowStep=Math.Max(slowStep,(float)delta);
        lastRead=time;
        float t=remaining;
        if(remaining>=.06f&&remaining<=slowStep+.0001f)
            t=Math.Min(remaining,-RailClock.Begin)*.5f;
        nearest=Math.Min(nearest,t);
        return -Math.Max(nearest,1e-6f);
    }

    internal void Release(RailWitness ear,Vector3 top)
    {
        if(!ear.Active||ear.Shot.Number<=last)return;
        Clear();
        last=ear.Shot.Number;
        if((ear.Allowed&Signs.Muzzle)==0)return;
        var n=ear.Shot.Axis;
        var t=top-n*Dot(n,top);
        if(!(t.LengthSquared()>.98f&&t.LengthSquared()<1.02f))return;
        origin=ear.Shot.Origin;
        axis=n;
        up=Normalize(t);
        live=last;
        first=true;
    }

    internal void Clear()
    {
        lastRead=double.NaN;
        nearest=float.PositiveInfinity;
        slowStep=0;
        live=0;
        first=false;
        origin=axis=up=default;
    }

    internal bool Sample(RailWitness ear,bool open,float remaining,out RailExposurePose pose)
    {
        pose=default;
        if(!open){Clear();return false;}
        if(ear.Active)
        {
            if(live!=ear.Shot.Number||(ear.Allowed&Signs.Muzzle)==0||!(ear.Age>=0&&ear.Age<RailClock.End))
            {
                Clear();return false;
            }
            // The shot exits in 1.82 ms. Give the trigger one true
            // frame at t=0, then immediately resume the real elapsed clock.
            float t=first?0:ear.Age;
            first=false;
            pose=new(t,origin,axis,up,ear.Eye,Quaternion.Identity,true);
            return true;
        }
        if(live!=0)Clear();
        if(!(ear.Charge>0&&float.IsFinite(remaining)&&remaining>=0))
        {
            Clear();
            return false;
        }
        float winding=Windup(ear.Clock,remaining);
        if(winding<RailClock.Begin)return false;
        // A delayed alignment or a final-frame loss of permission can still
        // cancel a fully charged shot. Never show the launch before Commit.
        pose=new(winding,ear.Origin,ear.Axis,ear.Up,ear.Eye,Quaternion.Identity,true);
        return true;
    }
}
