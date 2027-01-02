// Derived from the owner's Castigator/Signal/jet.frag.
// SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Princeps.Transit;

// Fixed memory. The reference has only one width per column and just two
// quadrature orders. Tabulate their smooth factors once, never a camera view.
internal sealed class RailIntegral
{
    const int W=448,H=216,Pitch=W+1,Bins=256,Step=512;
    const float Pixels=RailRay.Pixels;
    readonly Vector4[] light=new Vector4[Pitch*(H+1)];
    readonly float[] widths=new float[Pitch];
    readonly Vector2[] points;
    static readonly float[] Bell=MakeBell();
    readonly int n;
    int key;
    internal RailIntegral(int count)
    {
        n=count;
        points=new Vector2[(Bins+1)*n];
        for(int j=0;j<=Bins;j++)
        {
            double r=.24+4.56*j/Bins,s=Math.Sinh(r);
            for(int k=0;k<n;k++)
            {
                double angle=(k+.5)*r/n;
                points[j*n+k]=new Vector2((float)(Math.Sinh(angle)/s),(float)(.39894228*r*Math.Cosh(angle)/(n*s)));
            }
        }
    }
    static float[] MakeBell()
    {
        var table=new float[7*Step+1];
        for(int i=0;i<table.Length;i++)
        {
            float x=(float)i/Step;
            table[i]=MathF.Exp(-.5f*x*x);
        }
        return table;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector4 Colour(uint c)
    {
        if(Sse41.IsSupported)
        {
            var b=Vector128.CreateScalarUnsafe(c).AsByte();
            return Sse2.ConvertToVector128Single(Sse41.ConvertToVector128Int32(b)).AsVector4();
        }
        return new Vector4(c&255,(c>>8)&255,(c>>16)&255,c>>24);
    }
    internal void Prepare(RailBank bank)
    {
        if(bank.SourceFrame<RailClock.Start){key=0;return;}
        if(bank.SourceFrame==key)return;
        var src=MemoryMarshal.Cast<byte,uint>(bank.DischargePixels);
        for(int x=0;x<W;x++)widths[x]=(src[x]>>24)*(1f/255);
        widths[W]=widths[W-1];
        for(int y=0,t=0,s=0;y<H;y++)
        {
            for(int x=0;x<W;x++,s++,t++)light[t]=Colour(src[s])*(1f/255);
            light[t]=light[t-1];t++;
        }
        Array.Copy(light,Pitch*(H-1),light,Pitch*H,Pitch);
        key=bank.SourceFrame;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector4 Mix(Vector4 a,Vector4 b,float w)
    {
        if(Fma.IsSupported)return Fma.MultiplyAdd((b-a).AsVector128(),Vector128.Create(w),a.AsVector128()).AsVector4();
        return a+(b-a)*w;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    Vector4 Pixel(int x,float fraction,float y)
    {
        int j=(int)y;
        int at=j*Pitch+x;
        var a=Mix(light[at],light[at+1],fraction);
        var b=Mix(light[at+Pitch],light[at+Pitch+1],fraction);
        return Mix(a,b,y-j);
    }

    internal Vector3 Sample(Vector3 origin,Vector3 ray,float start,float end,out float t)
    {
        float transverse=MathF.Abs(ray.X);
        t=Math.Clamp(-origin.X/(transverse<1e-7f?1e-7f:ray.X),start,end);
        if(transverse>.999995f)
        {
            var p=origin+t*ray;
            float x=Math.Clamp(271.5f-p.Z*Pixels,0,W-1);
            var v=Pixel((int)x,x-(int)x,Math.Clamp(107.5f-p.Y*Pixels,0,H-1));
            return new Vector3(v.X,v.Y,v.Z);
        }
        float f=Math.Clamp((transverse-.15f)/.51f,0,1);
        f=f*f*(3-2*f);
        float u=(start+end)*(.5f*(1-f))+t*f;
        Vector3 c=origin+ray*u;
        float du=-ray.Z*Pixels,dv=-ray.Y*Pixels;
        float px=271.5f-c.Z*Pixels,py=107.5f-c.Y*Pixels;
        int row=Math.Min(Bins-1,(int)(f*Bins));
        float fraction=f*Bins-row;
        int left=row*n,right=left+n;
        float a=start-u,b=end-u;
        Vector4 sum=default;
        float moment=0;
        for(int i=0;i<n;i++)
        {
            var r=points[left+i];
            r+=(points[right+i]-r)*fraction;
            for(int side=0;side<2;side++)
            {
                float extent=side==0?a:b;
                if(MathF.Abs(extent)<1e-4f)continue;
                float t0=r.X*extent;
                float z=MathF.Min(W-1,MathF.Max(0,px+t0*du));
                int ix=(int)z;
                float dx=z-ix;
                float q=widths[ix]+(widths[ix+1]-widths[ix])*dx;
                float inv=1/MathF.Max(.069f,(7*q)*q);
                float w=MathF.Abs((c.X+t0*ray.X)*inv);
                if(w>6.5f)continue;
                float y=MathF.Min(H-1,MathF.Max(0,py+t0*dv));
                Vector4 v=Pixel(ix,dx,y);
                int it=(int)(w*Step);
                float e=Bell[it]+(Bell[it+1]-Bell[it])*(w*Step-it);
                v*=e*(r.Y*MathF.Abs(extent))*inv;
                sum+=v;
                moment+=t0*(v.X*.3f+v.Y*.6f+v.Z*.1f);
            }
        }
        float total=sum.X*.3f+sum.Y*.6f+sum.Z*.1f;
        if(total>1e-6f)t=Math.Clamp(u+moment/total,start,end);
        return new Vector3(sum.X,sum.Y,sum.Z);
    }
}
