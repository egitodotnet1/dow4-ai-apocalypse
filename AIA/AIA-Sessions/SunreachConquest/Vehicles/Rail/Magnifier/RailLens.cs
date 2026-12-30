using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Princeps.Transit;

// Reconstruct sample midpoints in the same display increments as the donor.
// A bilinear sampler cannot undo the inverse tone curve across a bright edge.
// These four scratch rows are the only intermediate storage. No camera history.
internal static class RailLens
{
    internal const int Width=2*RailField.X+1,Height=2*RailField.Y+1,Bytes=Width*Height*8;
    const int Pitch=Width*8;
    internal static bool Useful(in RailWindow window)
    {
        var pixels=(window.Upper-window.Lower)/window.PixelPitch;
        return pixels.X>=3.5f*RailField.X||pixels.Y>=3.5f*RailField.Y;
    }
    internal static Vector2 UV(int x,int y)=>new((x*4+.5f)/Width,(y*4+.5f)/Height);

    // Monotone cubic midpoint. Never brighten a local peak, undershoot a
    // trough or spill through two black neighbours. Retain every even tap.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector4 Mid(Vector4 a,Vector4 b,Vector4 c,Vector4 d)
    {
        var centre=b+c;
        var estimate=centre*.5f+(centre-(a+d))*.0625f;
        return Vector4.Min(Vector4.Max(estimate,Vector4.Min(b,c)),Vector4.Max(b,c));
    }
    static void Row(ReadOnlySpan<Vector4> src,Span<Vector4> dst,int y)
    {
        int i=RailField.Width*Math.Min(y,RailField.Y);
        Vector4 a=src[i],b=a;
        for(int x=0;x<RailField.X;x++)
        {
            var c=src[i+x+1];
            var d=x+2>RailField.X?c:src[i+x+2];
            dst[2*x]=b;
            dst[2*x+1]=Mid(a,b,c,d);
            a=b;b=c;
        }
        dst[Width-1]=b;
    }
    static void Line(ReadOnlySpan<Vector4> row,Span<byte> dst,RailTone tone,float gain)
    {
        // Significant light usually occupies a small central strip. Do not
        // convert the clipped margin to half floats a second time.
        int first=0,end=row.Length;
        while(first<end && (row[first].X+row[first].Y+row[first].Z)==0)first++;
        if(first==end){dst.Clear();return;}
        while(end>first && (row[end-1].X+row[end-1].Y+row[end-1].Z)==0)end--;
        dst.Slice(0,first*8).Clear();
        dst.Slice(end*8).Clear();
        tone.Volume(row.Slice(first,end-first),dst.Slice(first*8,(end-first)*8),gain);
    }
    internal static void Paint(ReadOnlySpan<Vector4> src,Span<byte> dst,RailTone tone,float gain)
    {
        if(src.Length!=RailField.Full||dst.Length!=Bytes)throw new ArgumentException("Magnified volume size");
        Span<Vector4> ring=stackalloc Vector4[4*Width];
        Span<Vector4> line=stackalloc Vector4[Width];
        Row(src,ring.Slice(0,Width),0);
        Row(src,ring.Slice(Width,Width),1);
        for(int j=0;j<RailField.Y;j++)
        {
            Span<Vector4> a=ring.Slice((Math.Max(0,j-1)&3)*Width,Width);
            Span<Vector4> b=ring.Slice((j&3)*Width,Width);
            Span<Vector4> c=ring.Slice(((j+1)&3)*Width,Width);
            Span<Vector4> d=ring.Slice(((j+2)&3)*Width,Width);
            Row(src,d,j+2);
            for(int x=0;x<Width;x++)line[x]=Mid(a[x],b[x],c[x],d[x]);
            Line(b,dst.Slice(j*2*Pitch,Pitch),tone,gain);
            Line(line,dst.Slice((j*2+1)*Pitch,Pitch),tone,gain);
        }
        Line(ring.Slice((RailField.Y&3)*Width,Width),dst.Slice((Height-1)*Pitch,Pitch),tone,gain);
    }
}
