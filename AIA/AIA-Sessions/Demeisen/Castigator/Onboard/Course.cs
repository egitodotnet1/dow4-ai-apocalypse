// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
namespace Demeisen.F30.Interior;

// All coordinates are local metres. The parent is the moving interior joint on the same skeleton as the hull.
internal enum Action { Arriving, Crossing, Inspecting, Turning, Recoiling, Stopped }

internal readonly record struct Mark(double Z, double Yaw, double Speed, double Travel,
    double Attention, double Lean, double Impact, double Elapsed, Action Task, int Arrivals);

internal interface IStep { void AfterTick(Course route,double heat); }

internal sealed class Course
{
    internal const double South=-6.07, North=4.82, Speed=1.326, Step=1.0/120, Width=1.7;
    const double Acceleration=1.61, Brake=2.18, AboutFace=2.055, EaseIn=.71;
    double z=North, goal=South, sign=-1, yaw=180, speed, travel;
    double waiting=EaseIn, turning, attention, stress, shock, brace;
    bool patrol=true, stopped;
    int arrivals;
    long ticks;
    double budget;
    Mark before;

    internal Course() => before=Current;

    // Render one simulation tick behind. A fractional frame still moves at 50, 75 or 144 Hz.
    internal Mark Display
    {
        get
        {
            double f=Clamp01(budget/Step);
            var b=Current;
            double Mix(double first,double last)=>first+f*(last-first);
            return new(Mix(before.Z,b.Z),Mix(before.Yaw,b.Yaw),Mix(before.Speed,b.Speed),
                Mix(before.Travel,b.Travel),Mix(before.Attention,b.Attention),
                Mix(before.Lean,b.Lean),Mix(before.Impact,b.Impact),
                Mix(before.Elapsed,b.Elapsed),b.Task,b.Arrivals);
        }
    }

    // Integrate a smooth velocity ramp on either side of a constant travel speed.
    internal static double Ease(double x)
    {
        const double w=.285;
        if(x>.5)return 1-Ease(1-x);
        if(x>=w)return (x-w*.5)/(1-w);
        double t=x/w;
        return w*t*t*t*(1-.5*t)/(1-w);
    }
    static double Clamp01(double f) => Math.Clamp(f,0,1);
    static double Smooth(double from,double to,double seconds) =>
        from+(to-from)*(1-Math.Exp(-Step/seconds));

    internal double Destination=>goal;
    internal bool PendingTurn=>turning>0;
    internal bool InPatrol=>patrol;
    internal Mark Current
    {
        get
        {
            var act=shock>.23?Action.Recoiling:turning>0?Action.Turning:
                speed>0?(speed<Speed*.83?Action.Arriving:Action.Crossing):
                stopped?Action.Stopped:Action.Inspecting;
            return new(z,yaw,speed,travel,attention,brace,shock,ticks*Step,act,arrivals);
        }
    }

    // Intent is local to this occupant. A request to reverse first spends the existing braking distance.
    internal bool Order(double localZ)
    {
        if(!double.IsFinite(localZ)||localZ<South||localZ>North)return false;
        if(!patrol&&!stopped&&goal==localZ)return true;
        patrol=false;
        goal=localZ;
        stopped=false;
        waiting=0;
        return true;
    }

    internal void Stop()
    {
        stopped=true;
        patrol=false;
        waiting=0;
    }

    internal void Resume()
    {
        patrol=true;
        stopped=false;
        waiting=0;
        goal=(turning>0?-sign:sign)>0?North:South;
    }

    internal void Fire()=>stress=Math.Max(stress,.86);
    internal void Hit(double force)
    {
        if(!double.IsFinite(force)||force<0||force>1)
            throw new ArgumentOutOfRangeException(nameof(force));
        shock=Math.Max(shock,force);
        stress=Math.Max(stress,force);
    }

    internal double Fraction=>Clamp01(budget/Step);

    // Advance a private copy to the middle of the next plant, so each tip can commit at takeoff.
    // The live movement never reads coordinates from that prediction.
    internal Mark Forecast(Course temp,int frames,double heat)
    {
        if(temp==null||temp==this||frames<0||frames>120)
            throw new ArgumentException("Separate lookahead required");
        (temp.z,temp.goal,temp.sign,temp.yaw,temp.speed,temp.travel)=(z,goal,sign,yaw,speed,travel);
        (temp.waiting,temp.turning,temp.attention,temp.stress,temp.shock,temp.brace)=
            (waiting,turning,attention,stress,shock,brace);
        (temp.patrol,temp.stopped,temp.arrivals,temp.ticks)=(patrol,stopped,arrivals,ticks);
        for(int i=0;i<frames;i++)temp.Tick(heat);
        return temp.Current;
    }

    internal Mark Advance(double gameDelta,double heat,IStep target=null)
    {
        if(!double.IsFinite(gameDelta)||gameDelta<0||gameDelta>2)
            throw new ArgumentOutOfRangeException(nameof(gameDelta));
        if(!double.IsFinite(heat)||heat<0||heat>1)
            throw new ArgumentOutOfRangeException(nameof(heat));
        budget+=gameDelta;
        int steps=(int)Math.Floor((budget+1e-11)/Step);
        budget-=steps*Step;
        for(int k=0;k<steps;k++)
        {
            before=Current;
            Tick(heat);
            target?.AfterTick(this,heat);
        }
        return Current;
    }

    void Tick(double heat)
    {
        ticks++;
        double signal=Math.Max(stress,Math.Max(heat*.69,shock));
        brace=Smooth(brace,signal,signal>brace?.058:.47);
        stress*=Math.Exp(-Step/.52);
        shock*=Math.Exp(-Step/.241);
        double inspect=(waiting>0||stopped)&&speed==0&&turning==0?.89:.08;
        attention=Smooth(attention,Math.Max(inspect,signal),.244);
        if(turning>0)
        {
            Turn();
            return;
        }
        if(waiting>0)
        {
            waiting=Math.Max(0,waiting-Step*(1-.26*heat));
            return;
        }
        if(stopped)
        {
            BrakeToRest();
            return;
        }
        double gap=(goal-z)*sign;
        if(gap<-.000001)
        {
            if(speed>0) BrakeToRest();
            else {turning=AboutFace;Turn();}
            return;
        }
        if(gap<=1e-6 && speed<=Brake*Step)
        {
            Arrive();
            return;
        }
        double limit=Speed*(1-.37*brace)*(1-.20*heat);
        // For constant braking, the distance of this step plus the remaining stopping
        // distance is bounded by the gap. Solve that quadratic for the end velocity.
        double h=Brake*Step;
        double end=Math.Max(0, Math.Sqrt(Math.Max(0,2*Brake*gap+h*h*.25-speed*h))-h*.5);
        double next=Math.Clamp(Math.Min(limit,end),Math.Max(0,speed-h),speed+Acceleration*Step);
        double distance=(speed+next)*.5*Step;
        if(distance>=gap-1e-9)
        {
            if(speed<=h+1e-10) {Arrive();return;}
            // An order inside the present stopping distance cannot erase momentum.
            BrakeToRest();
            return;
        }
        Move(distance,next);
    }

    void Move(double distance,double next)
    {
        z+=distance*sign;
        travel+=distance;
        speed=next;
        if(z<South-1e-6||z>North+1e-6)
            throw new InvalidOperationException("Route left the corridor");
    }

    void BrakeToRest()
    {
        if(speed==0)return;
        double next=Math.Max(0,speed-Brake*Step);
        double distance=(speed+next)*.5*Step;
        double bound=sign>0?North-z:z-South;
        Move(Math.Min(Math.Max(0,bound),distance),next);
    }

    void Arrive()
    {
        travel+=Math.Abs(goal-z);
        z=goal;
        speed=0;
        ++arrivals;
        if(!patrol) {stopped=true;return;}
        waiting=sign<0?2.43:3.12;
        goal=sign<0?North:South;
    }

    void Turn()
    {
        turning=Math.Max(0,turning-Step*(1-.38*brace));
        double f=Ease(Clamp01(1-turning/AboutFace));
        yaw=180*(sign<0?1-f:f);
        if(turning==0) sign=-sign;
    }
}
