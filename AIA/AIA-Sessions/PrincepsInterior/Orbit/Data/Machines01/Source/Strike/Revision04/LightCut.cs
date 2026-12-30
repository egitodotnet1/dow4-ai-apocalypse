using System;
using System.Numerics;
using static System.MathF;

namespace Princeps.Transit;

// Remove the empty corners of the additive donor cards. The two original
// triangles may bend separately because a hit is limited to a real surface.
// Split along A-C as before. Each half has three optional clipped corners.
internal sealed class LightCut
{
    internal const int Points=10,Indices=24;
    readonly Vector4[] cuts=new Vector4[ImpactAtlas.Frames];
    internal Vector4 this[int i]=>cuts[i];

    internal LightCut(ImpactAtlas atlas,ReadOnlySpan<byte> display)
    {
        const int size=ImpactAtlas.Size;
        if(display.Length!=size*size*4)throw new ArgumentException("Strike extent");
        for(int f=0;f<cuts.Length;f++)
        {
            if(!StrikeDisplay.Additive(f))continue;
            var q=atlas.UV[f]*size;
            int x0=(int)Floor(q.X),y0=(int)Floor(q.Y);
            int w=(int)Ceiling(q.Z)-x0,h=(int)Ceiling(q.W)-y0;
            int a=w+h,b=a,c=a,d=a;
            for(int y=0;y<h;y++)
            for(int x=0;x<w;x++)
            {
                int p=4*((y0+y)*size+x0+x);
                if(display[p+3]==0)continue;
                a=Math.Min(a,x+y);
                b=Math.Min(b,w-1-x+y);
                c=Math.Min(c,w-1-x+h-1-y);
                d=Math.Min(d,x+h-1-y);
            }
            // With a one-texel bilinear footprint in U and V, subtracting
            // four leaves a further two-texel margin. Use the longer side
            // for non-square cards and keep each pair of cuts disjoint.
            float extent=Math.Max(w,h);
            float Trim(int distance)=>Math.Clamp((distance-4)/extent,0,.475f);
            cuts[f]=new(Trim(a),Trim(b),Trim(c),Trim(d));
        }
    }

    internal static void Faces(Span<int> dst,int start)
    {
        for(int i=0;i<4;i++)
        {
            int k=3*i;
            dst[k]=start;
            dst[k+1]=start+1+i;
            dst[k+2]=start+2+i;
            dst[12+k]=start+5;
            dst[13+k]=start+6+i;
            dst[14+k]=start+(i==3?0:7+i);
        }
    }

    internal void Write(in Fragment t,Vector4 rect,Span<Vector3> v,Span<Vector2> uv)
    {
        var k=cuts[t.Frame];
        v[0]=Vector3.Lerp(t.A,t.C,k.X*.5f);
        v[1]=Vector3.Lerp(t.A,t.B,k.X);
        v[2]=Vector3.Lerp(t.B,t.A,k.Y);
        v[3]=Vector3.Lerp(t.B,t.C,k.Y);
        v[4]=Vector3.Lerp(t.C,t.B,k.Z);
        v[5]=Vector3.Lerp(t.C,t.A,k.Z*.5f);
        v[6]=Vector3.Lerp(t.C,t.D,k.Z);
        v[7]=Vector3.Lerp(t.D,t.C,k.W);
        v[8]=Vector3.Lerp(t.D,t.A,k.W);
        v[9]=Vector3.Lerp(t.A,t.D,k.X);
        Vector2 a=new(rect.X,rect.Y),b=new(rect.Z,rect.Y);
        Vector2 c=new(rect.Z,rect.W),d=new(rect.X,rect.W);
        uv[0]=Vector2.Lerp(a,c,k.X*.5f);
        uv[1]=Vector2.Lerp(a,b,k.X);
        uv[2]=Vector2.Lerp(b,a,k.Y);
        uv[3]=Vector2.Lerp(b,c,k.Y);
        uv[4]=Vector2.Lerp(c,b,k.Z);
        uv[5]=Vector2.Lerp(c,a,k.Z*.5f);
        uv[6]=Vector2.Lerp(c,d,k.Z);
        uv[7]=Vector2.Lerp(d,c,k.W);
        uv[8]=Vector2.Lerp(d,a,k.W);
        uv[9]=Vector2.Lerp(a,d,k.X);
    }
}
