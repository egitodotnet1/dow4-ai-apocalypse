using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Princeps.Transit;

// The approved reference adds light after its display curve. In the game
// emission is added before that curve. Convert a recorded display increment
// back to light relative to the selected air level. No framebuffer readback.
public sealed class RailTone
{
    public const float Radiance=8f;
    public static readonly Vector3 Air=new Vector3(45,52,61)/255f;
    const int Count=4096;
    readonly Half[] red=new Half[Count+1],green=new Half[Count+1],blue=new Half[Count+1];
    public Vector3 Background{get;private set;}
    public int Revision{get;private set;}
    public RailTone()=>Set(Air);
    public static float Inverse(float code)
    {
        code=Math.Clamp(code,0,1);
        float v=code<=.04045f?code/12.92f:MathF.Pow((code+.055f)/1.055f,2.4f);
        float a=2.51f-2.43f*v,b=.59f*v-.03f;
        return (b+MathF.Sqrt(b*b+.56f*v*a))/(2*a);
    }
    static void Curve(Half[] table,float level)
    {
        float initial=Inverse(level);
        for(int i=0;i<=Count;i++)
            table[i]=(Half)Math.Clamp((Inverse(level+(float)i/Count)-initial)/Radiance,0,1);
    }
    public void Set(Vector3 background)
    {
        if(!float.IsFinite(background.LengthSquared()))throw new ArgumentOutOfRangeException(nameof(background));
        var b=Vector3.Clamp(background,default,Vector3.One);
        if(Revision!=0&&b==Background)return;
        Curve(red,b.X);Curve(green,b.Y);Curve(blue,b.Z);
        Background=b;Revision++;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void Put(Span<Half> dst,int j,Half r,Half g,Half b)
    {
        dst[j]=r;dst[j+1]=g;dst[j+2]=b;
        dst[j+3]=(r==(Half)0&&g==(Half)0&&b==(Half)0)?(Half)0:(Half)1;
    }
    public void Plane(ReadOnlySpan<byte> image,Span<byte> upload,float power)
    {
        if(upload.Length!=image.Length*2||image.Length%4!=0||!(power>=0&&power<=1))
            throw new ArgumentException("Railgun broadside");
        var dst=MemoryMarshal.Cast<byte,Half>(upload);
        float gain=Count*power/255;
        for(int j=0;j<image.Length;j+=4)
        {
            int ri=(int)(image[j]*gain+.5f),gi=(int)(image[j+1]*gain+.5f),bi=(int)(image[j+2]*gain+.5f);
            Put(dst,j,red[ri],green[gi],blue[bi]);
        }
    }
    public void Volume(ReadOnlySpan<Vector4> image,Span<byte> upload,float power)
    {
        if(upload.Length!=image.Length*8||!(power>=0&&power<=1))throw new ArgumentException("Railgun perspective");
        var dst=MemoryMarshal.Cast<byte,Half>(upload);
        float gain=Count*power;
        for(int i=0;i<image.Length;i++)
        {
            Vector4 c=image[i];
            int ri=Math.Min((int)(c.X*gain+.5f),Count),gi=Math.Min((int)(c.Y*gain+.5f),Count);
            int bi=Math.Min((int)(c.Z*gain+.5f),Count);
            Put(dst,4*i,red[ri],green[gi],blue[bi]);
        }
    }
}
