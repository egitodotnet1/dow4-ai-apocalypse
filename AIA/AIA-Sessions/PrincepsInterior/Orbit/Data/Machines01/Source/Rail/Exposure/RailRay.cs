// Derived from the owner's Castigator/Signal/jet.frag.
// SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Princeps.Transit;

// Coordinates in the immutable launch frame. X across the tube, Y up, Z forward.
// Profile samples are linear magnitudes, with encoded width in the fourth byte.
public static class RailRay
{
    public const float Scale=1.5f;
    internal const float Pixels=(float)(RailClock.Scale*.5);
    internal static readonly Vector3 Min=new(-15,-11.65f,-18.91f),Max=new(15,11.65f,29.31f);
    const int W=RailBank.Width,H=RailBank.Height;
    static readonly Vector3 Luma=new(.3f,.6f,.1f);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector4 Unpack(uint word)
    {
        if(Sse41.IsSupported)
        {
            var bytes=Vector128.CreateScalarUnsafe(word).AsByte();
            return Sse2.ConvertToVector128Single(Sse41.ConvertToVector128Int32(bytes)).AsVector4();
        }
        return new Vector4(word&255,(word>>8)&255,(word>>16)&255,word>>24);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector4 Mix(Vector4 a,Vector4 b,float t)=>a+(b-a)*t;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector4 Profile(ReadOnlySpan<uint> map,float u,float v)
    {
        u=Math.Clamp(u,0,W-1);
        v=Math.Clamp(v,0,H-1);
        int col=Math.Min((int)u,W-2),row=Math.Min((int)v,H-2),i=col+row*W;
        Vector4 a=Mix(Unpack(map[i]),Unpack(map[i+1]),u-col);
        Vector4 b=Mix(Unpack(map[i+W]),Unpack(map[i+W+1]),u-col);
        return Mix(a,b,v-row);
    }
    static float Inv(float value)=>MathF.Abs(value)<1e-7f?1e7f:1/value;
    public static bool Clip(Vector3 o,Vector3 d,out float start,out float end)
    {
        var inverse=new Vector3(Inv(d.X),Inv(d.Y),Inv(d.Z));
        var a=(Min-o)*inverse;
        var b=(Max-o)*inverse;
        var lo=Vector3.Min(a,b);
        var hi=Vector3.Max(a,b);
        start=MathF.Max(0,MathF.Max(lo.X,MathF.Max(lo.Y,lo.Z)));
        end=MathF.Min(hi.X,MathF.Min(hi.Y,hi.Z));
        return end>start;
    }
    // Directions are unit length. RGB contains the integrated incident light
    // and distance is the depth of its first luminance moment along the ray.
    public static Vector3 Sample(RailBank bank,Vector3 origin,Vector3 ray,bool low,out float distance)
    {
        distance=0;
        if(bank.SourceFrame<RailClock.Start || !Clip(origin,ray,out float a,out float b))return default;
        var map=MemoryMarshal.Cast<byte,uint>(bank.DischargePixels);
        Vector3 rgb=Integrate(map,origin,ray,a,b,low?20:40,out distance)*bank.Strength;
        return MaxLight(rgb)>=.002f?rgb:default;
    }
    internal static float MaxLight(Vector3 v)=>MathF.Max(v.X,MathF.Max(v.Y,v.Z));

    internal static Vector3 Integrate(ReadOnlySpan<uint> map,Vector3 origin,Vector3 d,
                                      float a,float b,int n,out float t)
    {
        float transverse=MathF.Abs(d.X);
        t=Math.Clamp(-origin.X*Inv(d.X),a,b);
        if(transverse>.999995f)
        {
            var p=origin+t*d;
            Vector4 rgb=Profile(map,271.5f-p.Z*Pixels,107.5f-p.Y*Pixels);
            return new Vector3(rgb.X,rgb.Y,rgb.Z)*(1f/255);
        }
        float f=Math.Clamp((transverse-.15f)/.51f,0,1);
        f=f*f*(3-2*f);
        float u=(a+b)*(.5f*(1-f))+t*f;
        Vector3 centre=origin+d*u;
        float x=centre.X,du=-d.Z*Pixels,dv=-d.Y*Pixels;
        float px=271.5f-centre.Z*Pixels,py=107.5f-centre.Y*Pixels;
        float density=.24f+4.56f*f;
        // Midpoint quadrature clustered towards the bore. One exponential per
        // ray supplies the positive and negative powers used in both half sums.
        double e0=Math.Exp(.5*density/n),step=e0*e0;
        float invSpan=.5f/MathF.Sinh(density);
        Vector4 sum=default;
        float moment=0;
        for(int half=0;half<2;half++)
        {
            float extent=(half==0?a:b)-u;
            if(MathF.Abs(extent)<1e-4f)continue;
            float sweep=extent*invSpan,weight=MathF.Abs(sweep)*density/n*(.39894228f/255);
            double e=e0;
            for(int i=0;i<n;i++,e*=step)
            {
                double inverse=1/e;
                float shift=sweep*(float)(e-inverse);
                float y=px+shift*du,z=py+shift*dv;
                var c=Profile(map,y,z);
                if(c.X+c.Y+c.Z==0)continue;
                float sigma=MathF.Max(.069f,(7f/(255*255))*c.W*c.W);
                float v=(x+shift*d.X)/sigma;
                if(MathF.Abs(v)>6.4f)continue;
                float w=(float)(e+inverse)*weight*MathF.Exp(-.5f*v*v)/sigma;
                c*=w;
                sum+=c;
                moment+=shift*(c.X*.3f+c.Y*.6f+c.Z*.1f);
            }
        }
        var result=new Vector3(sum.X,sum.Y,sum.Z);
        float total=Vector3.Dot(result,Luma);
        if(total>1e-6f)t=Math.Clamp(u+moment/total,a,b);
        return result;
    }
}
