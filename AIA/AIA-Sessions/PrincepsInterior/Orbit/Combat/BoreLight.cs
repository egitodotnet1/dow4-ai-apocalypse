using System;
using Princeps.Transit;
using static System.MathF;

namespace Princeps.Ground;

// Discharge and reflection tables are display-referred increments. Build
// a small inverse shoulder once. Store square-root coverage and unassociated
// colour so the Lit additive pass can carry faint light without black fringes.
internal static class BoreLight
{
    internal const int W=RailBank.PortWidth,H=RailBank.PortHeight,Strip=RailBank.StripLength,Rows=64;
    internal const float Energy=7.5f;
    const int Steps=4096;
    static readonly float[] Aperture=Inverse(.065f),Sleeve=Inverse(.225f);

    static float Linear(float s)
    {
        float x=s<=.04045f?s/12.92f:Pow((s+.055f)/1.055f,2.4f);
        // Invert the original (2.51x^2+.03x)/(2.43x^2+.59x+.14).
        float a=2.51f-2.43f*x,b=.03f-.59f*x;
        return (Sqrt(b*b+.56f*a*x)-b)/(2*a);
    }

    static float[] Inverse(float rest)
    {
        var map=new float[Steps+1];
        float baseLight=Linear(rest);
        for(int i=0;i<=Steps;i++)
        {
            float s=rest+i/(float)Steps;
            map[i]=(Linear(Min(1,s))-baseLight)/Energy;
        }
        return map;
    }

    static int Clamp(float f)=>Math.Clamp((int)(f+.5f),0,Steps);

    static void Sample(Span<Half> pixels,int i,float r,float g,float b)
    {
        float a=Sqrt(Max(r,Max(g,b)));
        if(!(a>0))
        {
            pixels[i]=pixels[i+1]=pixels[i+2]=pixels[i+3]=(Half)0;
            return;
        }
        float k=1/a;
        pixels[i]=(Half)(k*r);
        pixels[i+1]=(Half)(k*g);
        pixels[i+2]=(Half)(k*b);
        pixels[i+3]=(Half)a;
    }

    // Two additional beam samples at ±2.5 source pixels. Clamp each side
    // separately. Wrapping would let the tip illuminate the last port.
    static float Line(ReadOnlySpan<byte> row,int i,int i0,int i1,int i2,int i3,float k)
        =>Aperture[Clamp(k*(row[i]+.15f*(row[i0]+row[i1]+row[i2]+row[i3])))];

    internal static void Openings(ReadOnlySpan<byte> source,float strength,Span<Half> dest)
    {
        if(source.Length!=W*H*3||dest.Length!=W*H*4||!(strength>=0&&strength<=1))
            throw new ArgumentException("Rail conductor frame");
        float k=Steps/255f*strength;
        for(int y=0;y<H;y++)
        {
            var row=source.Slice(y*W*3,W*3);
            for(int x=0;x<W;x++)
            {
                int i=x*3;
                int a=Math.Max(0,i-9),b=Math.Max(0,i-6),c=Math.Min((W-1)*3,i+6),d=Math.Min((W-1)*3,i+9);
                Sample(dest,(y*W+x)*4,Line(row,i,a,b,c,d,k),
                    Line(row,i+1,a+1,b+1,c+1,d+1,k),Line(row,i+2,a+2,b+2,c+2,d+2,k));
            }
        }
    }

    internal static void Metal(ReadOnlySpan<byte> source,float strength,Span<Half> dest)
    {
        if(source.Length!=Strip*3||dest.Length!=Strip*Rows*4||!(strength>=0&&strength<=1))
            throw new ArgumentException("Rail reflection frame");
        for(int y=0;y<Rows;y++)
        {
            float k=1.12f*strength*Steps*y/(255*(Rows-1));
            for(int x=0;x<Strip;x++)
            {
                int i=x*3;
                Sample(dest,4*(y*Strip+x),Sleeve[Clamp(k*source[i])],Sleeve[Clamp(k*source[i+1])],
                       Sleeve[Clamp(k*source[i+2])]);
            }
        }
    }
}
