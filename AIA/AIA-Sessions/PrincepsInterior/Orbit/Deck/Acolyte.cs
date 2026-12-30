using System;
using System.Numerics;
using Demeisen.F30.Interior;
using static System.Numerics.Vector3;
using static Princeps.Sunreach.Footways;

namespace Princeps.Sunreach;

// The body and route stay at the original human scale. Only the aisle grows.
// The outermost standing projection of all 600 sampled native frames is 1.6131 m.
// Use a circumscribed volume through the turn and during an unscheduled recoil.
internal sealed class Acolyte
{
    internal const float Tool=1.677f, Buffer=.036f;
    internal static readonly Vector3 Origin=new Vector3(20.4975f,78.772f,0)*Scale;
    internal readonly Duty Duty;
    internal Acolyte(Duty clock=null)=>Duty=clock??new Duty();
    internal Mark Pose=>Duty.Route.Display;
    internal Vector3 Foot=>Origin+UnitZ*(float)Pose.Z;
    internal Vector3 Last {get; private set;}=Origin+UnitZ*4.82f;
    internal float ClockScale {get; private set;}=1;
    internal int Yielded {get; private set;}
    internal float Minimum {get; private set;}=float.PositiveInfinity;
    internal float Travel=>(float)Pose.Travel;

    static bool SameDeck(Vector3 p)=>p.Y<Origin.Y+3.31f&&p.Y>Origin.Y-2.14f;

    public float Gap(Vector3 p)
    {
        if(!SameDeck(p))return float.PositiveInfinity;
        Vector3 to=p-Foot;
        return MathF.Sqrt(to.X*to.X+to.Z*to.Z)-Tool-Radius;
    }

    // Advance before testing an input substep. A worker slows to a halt before walking into
    // a stationary player. Crossing in the clear lane never delays the worker.
    internal void Advance(double seconds,Vector3 passenger,double heat)
    {
        if(!double.IsFinite(seconds)||seconds<0||seconds>.12501)throw new ArgumentOutOfRangeException();
        Last=Foot;
        var route=Duty.Route;
        float gap=Gap(passenger);
        float lateral=Math.Abs(passenger.X-Origin.X)-(Tool+Radius);
        float target=1;
        float dz=passenger.Z-Last.Z;
        var mark=route.Current;
        double sign=Math.Sign(route.Destination-mark.Z);
        if(gap<1.65f && lateral<Buffer+.057f && (sign*dz>0 || mark.Speed<.088))
        {
            float t=Math.Clamp((gap-Buffer-.026f)/1.08f,0f,1f);
            target=t*t*(3-2*t);
        }
        float safe=Math.Max(0,(gap-Buffer-.014f)/Math.Max(.001f,(float)(seconds*Course.Speed)));
        // An already passing priest may always move away from the player.
        if(mark.Speed>.08 && sign*dz<0 || lateral>Buffer+.003f)safe=1;
        ClockScale=Math.Min(safe,Math.Clamp(target,ClockScale-(float)seconds*4,ClockScale+(float)seconds*2.61f));
        if(ClockScale<.98f) Yielded++;
        Duty.Advance(seconds*ClockScale,heat);
        Minimum=Math.Min(Minimum,Gap(passenger));
    }

    internal bool Allows(Vector3 from,Vector3 to)
    {
        // Motor substeps are under 21 mm. Shrink the test limit only for separation.
        float d=Gap(to);
        return d>=Buffer+.006f || d>=Gap(from) && d>0;
    }

    internal float Reach(Vector3 start,Vector3 dir,float stop,float padding)
    {
        // Keep a lens and a shot out of the native robe, even as the staff turns.
        Vector3 p=start-Foot;
        float r=.66f+padding;
        float a=dir.X*dir.X+dir.Z*dir.Z;
        float b=p.X*dir.X+p.Z*dir.Z;
        float c=p.X*p.X+p.Z*p.Z-r*r;
        if(a<1e-10f)return stop;
        float discriminant=b*b-a*c;
        if(discriminant<0)return stop;
        float t=(-b-MathF.Sqrt(discriminant))/a;
        if(t<0 || t>=stop)return stop;
        float y=p.Y+t*dir.Y;
        return y>=-padding && y<=2.58f+padding?t:stop;
    }
}
