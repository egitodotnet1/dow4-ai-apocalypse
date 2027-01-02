// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.F30.Interior;

internal readonly record struct Curve(Vector3 A,Vector3 B,Vector3 End,float Reserve);

internal static class Articulation
{
    const float Rad=MathF.PI/180;
    static readonly float[] Chain={1,5,24,54,85,113,141,157,154};

    // Calculate the weight-bearing supports first. Each terminal remains rigid relative to the floor,
    // with the middle section parallel to the chord. The two outer sections supply the flex.
    internal static Curve Meet(Vector3 root, Vector3 target, Vector3 lengths, int index)
    {
        float size=Vector3.Distance(root,target);
        float reserve=lengths.X+lengths.Y+lengths.Z-size;
        float gap=size-lengths.Y;
        if(!float.IsFinite(reserve)||gap<=MathF.Abs(lengths.X-lengths.Z)||reserve<-.00001f)
            throw new InvalidOperationException($"Unreachable support {index} spare {reserve:F6} m");
        var axis=(target-root)/size;
        float along=(lengths.X*lengths.X-lengths.Z*lengths.Z+gap*gap)/(2*gap);
        float bow=MathF.Sqrt(MathF.Max(0,lengths.X*lengths.X-along*along));
        Vector3 face=index switch
        {
            0=>new(-.8f,0,.71f), 1=>new(.12f,0,-1),
            2=>new(-.79f,0,-.52f), 3=>new(.87f,0,.45f),
            _=>throw new ArgumentOutOfRangeException(nameof(index))
        };
        Vector3 bend=Vector3.Normalize(face-Vector3.Dot(face,axis)*axis);
        Vector3 first=root+axis*along+bend*bow;
        Vector3 second=first+axis*lengths.Y;
        return new Curve(first,second,target,reserve);
    }

    // Position each of the nine existing links. Lead at the skull, carry the bow over
    // the head, and keep the probe facing the destination even during the return swing.
    internal static Vector3 Crown(Mark m,int link)
    {
        float lag=(8-link)*.046f;
        float t=(float)m.Elapsed-lag;
        float travel=(float)(m.Speed/Course.Speed);
        float swing=MathF.Sin(1.72f*t+link*.283f);
        float bend=Chain[link]+(.45f+.59f*travel)*swing+
            (float)m.Lean*(link>5?4.1f:1.15f)+(float)m.Impact*MathF.Cos(link*.57f)*1.28f;
        float a=bend*Rad;
        float heading=-10.2f+3.2f*MathF.Sin(.991f*t+.273f*link)+(float)m.Attention*2.33f;
        return Stride.Spin(new(0,MathF.Cos(a),MathF.Sin(a)),heading);
    }

    internal static float SkullYaw(Mark m)=>(float)(12.31*Math.Sin(1.815*m.Elapsed)+
        6.17*Math.Sin(3.09*m.Elapsed+.561)-18.4*m.Attention);
    internal static float SkullPitch(Mark m)=>(float)(17.1+2.76*Math.Cos(1.99*m.Elapsed)+
        2.81*m.Attention+4.42*m.Lean+1.22*m.Impact);

    internal static Vector3 Body(Mark m)
    {
        double effort=m.Speed/Course.Speed;
        double pulse=m.Travel*2*Math.PI/.5746;
        double sway=.0038*Math.Cos(m.Elapsed*1.437)+.013*effort*Math.Cos(pulse);
        double dip=.007*effort*Math.Sin(pulse*2+.27)+.0035*Math.Cos(m.Elapsed*1.62);
        return new Vector3((float)sway,(float)(-.016+dip-.013*m.Lean-.009*m.Impact),
            (float)(-.009*m.Impact+.004*effort*Math.Cos(pulse+.37)));
    }
}
