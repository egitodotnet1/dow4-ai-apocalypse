using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// A triangle query per rigid part, in that part's skin bind space. The baked tree is independent
// of renderer swaps. A shot must still fit between balusters and pass under the arch.
internal sealed class Screen : IBoundary
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Face
    {
        public Vector3 A,B,C;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Box
    {
        public Vector3 Lo,Hi;
        public int Index,Count;
        // For a branch, the children occupy adjacent slots. A leaf points to the first triangle.
    }
    internal const int Tag=0x31594152;
    internal const int Slots=384;
    readonly Cluster[] parts;
    internal readonly Matrix4x4[] ToRest=new Matrix4x4[Slots];
    internal int Triangles {get;}
    internal int Probes {get;private set;}

    sealed class Cluster
    {
        public int Slot;
        public Box[] Bvh;
        public Face[] Mesh;
    }

    static T[] Chunk<T>(Stream stream,int count) where T:unmanaged
    {
        T[] array=new T[count];
        var bytes=MemoryMarshal.AsBytes(array.AsSpan());
        while(bytes.Length>0)
        {
            int n=stream.Read(bytes);
            if(n<=0)throw new EndOfStreamException();
            bytes=bytes[n..];
        }
        return array;
    }

    internal Screen(Stream input)
    {
        Array.Fill(ToRest,Matrix4x4.Identity);
        using var zip=new ZLibStream(input,CompressionMode.Decompress,true);
        using var reader=new BinaryReader(zip);
        if(reader.ReadInt32()!=Tag)throw new InvalidDataException("Ray bank signature");
        int size=reader.ReadInt32();
        if(size<=0||size>Slots)throw new InvalidDataException("Ray bank size");
        parts=new Cluster[size];
        for(int i=0;i<size;i++)
        {
            int slot=reader.ReadInt32(),n=reader.ReadInt32(),m=reader.ReadInt32();
            if(slot<0||slot>=Slots||m<=0||m>12000000-Triangles||n<1||n>2*m)
                throw new InvalidDataException("Rig id or face count");
            Triangles+=m;
            Box[] boxes=Chunk<Box>(zip,n);
            for(int j=0;j<boxes.Length;j++)
            {
                ref readonly Box b=ref boxes[j];
                if(b.Index<0 || b.Count<0 || (b.Count==0?(b.Index<=j||b.Index>=n-1):b.Index>m-b.Count))
                    throw new InvalidDataException("Corrupt tree");
            }
            parts[i]=new Cluster{Slot=slot,Bvh=boxes,Mesh=Chunk<Face>(zip,m)};
        }
        if(zip.ReadByte()!=-1)throw new InvalidDataException("Trailing tree bytes");
    }

    // Lift only the affected leaf vertices on the private Caldera surface.
    // Tree order and horizontal footprints never change. Refit Y from both
    // children so no old bounding plane can hide a ray entering the bowl.
    internal int Refit(int i,int j,int extent,float[] heights)
    {
        const int count=561;
        const float pitch=5.244f;
        if(parts.Length!=1||parts[0].Slot!=0||heights.Length!=count*count)
            throw new InvalidDataException("Not the private Caldera ground tree");
        var field=parts[0];
        var boxes=field.Bvh;
        float left=(i-281)*pitch-.02f,right=left+(extent-1)*pitch+.04f;
        float back=(278-j)*pitch+.02f,front=back-(extent-1)*pitch-.04f;
        int edits=0;
        bool Fit(ref Vector3 p)
        {
            if(p.X<left||p.X>right||p.Z<front||p.Z>back)return false;
            int u=281+(int)MathF.Round(p.X/pitch),v=278-(int)MathF.Round(p.Z/pitch);
            float y=heights[u*count+v];
            if(p.Y==y)return false;
            p.Y=y;
            return true;
        }
        bool Visit(int slot)
        {
            ref var b=ref boxes[slot];
            if(b.Lo.X>right||b.Hi.X<left||b.Lo.Z>back||b.Hi.Z<front)return false;
            if(b.Count==0)
            {
                if(!(Visit(b.Index)|Visit(b.Index+1)))return false;
                b.Lo.Y=Math.Min(boxes[b.Index].Lo.Y,boxes[b.Index+1].Lo.Y);
                b.Hi.Y=Math.Max(boxes[b.Index].Hi.Y,boxes[b.Index+1].Hi.Y);
                return true;
            }
            float lo=float.MaxValue,hi=float.MinValue;
            int old=edits;
            for(int t=b.Index;t<b.Index+b.Count;t++)
            {
                ref var triangle=ref field.Mesh[t];
                if(Fit(ref triangle.A)|Fit(ref triangle.B)|Fit(ref triangle.C))edits++;
                lo=Math.Min(lo,Math.Min(triangle.A.Y,Math.Min(triangle.B.Y,triangle.C.Y)));
                hi=Math.Max(hi,Math.Max(triangle.A.Y,Math.Max(triangle.B.Y,triangle.C.Y)));
            }
            if(edits==old)return false;
            b.Lo.Y=lo-.0005f;
            b.Hi.Y=hi+.0005f;
            return true;
        }
        Visit(0);
        return edits;
    }

    // Inverse ray directions use a large finite sentinel on parallel axes to avoid 0*infinity.
    static float Invert(float n)=>Math.Abs(n)<1e-10f?MathF.CopySign(1e12f,n):1f/n;
    static float Overlap(in Box b,Vector3 p,Vector3 inv,Vector3 radius,float end)
    {
        Vector3 a=(b.Lo-radius-p)*inv;
        Vector3 z=(b.Hi+radius-p)*inv;
        Vector3 u=Min(a,z),v=Max(a,z);
        float lo=Math.Max(0,Math.Max(u.X,Math.Max(u.Y,u.Z)));
        float hi=Math.Min(end,Math.Min(v.X,Math.Min(v.Y,v.Z)));
        return lo<=hi?lo:float.PositiveInfinity;
    }
    static bool Inside(Vector3 p,in Face tri,Vector3 n)
    {
        return Dot(Cross(tri.B-tri.A,p-tri.A),n)>=-1e-8f &&
               Dot(Cross(tri.C-tri.B,p-tri.B),n)>=-1e-8f &&
               Dot(Cross(tri.A-tri.C,p-tri.C),n)>=-1e-8f;
    }

    // For a swept sphere, solve the three finite cylinders and their round ends.
    // Retain the small transverse gap when endpoints are hundreds of
    // metres away. A float squared at 326 m can erase a whole handspan.
    static double Wide(Vector3 a,Vector3 b)=>
        (double)a.X*b.X+(double)a.Y*b.Y+(double)a.Z*b.Z;

    static float Round(Vector3 p,Vector3 d,double rr,double speed2,float stop)
    {
        double c=Wide(p,p)-rr;
        if(c<=0)return 0;
        double b=Wide(d,p);
        if(b>=0||speed2<1e-18)return stop;
        double discriminant=b*b-speed2*c;
        if(discriminant<0)return stop;
        return Math.Min(stop,(float)(c/(Math.Sqrt(discriminant)-b)));
    }

    static float Edge(Vector3 p,Vector3 d,Vector3 e,double rr,double speed2,float stop)
    {
        stop=Round(p,d,rr,speed2,stop);
        if(stop==0)return 0;
        double length2=Wide(e,e);
        if(length2<1e-10)return stop;
        double ep=Wide(e,p)/length2,ed=Wide(e,d)/length2;
        double x=p.X-ep*e.X,y=p.Y-ep*e.Y,z=p.Z-ep*e.Z;
        double c=x*x+y*y+z*z-rr;
        if(c<=0)return ep>=0&&ep<=1?0:stop;
        double u=d.X-ed*e.X,v=d.Y-ed*e.Y,w=d.Z-ed*e.Z;
        double b=x*u+y*v+z*w;
        if(b>=0)return stop;
        double a=u*u+v*v+w*w;
        if(a<1e-18)return stop;
        double discriminant=b*b-a*c;
        if(discriminant<0)return stop;
        double time=c/(Math.Sqrt(discriminant)-b);
        double fraction=ep+time*ed;
        return time<stop&&fraction>=0&&fraction<=1?(float)time:stop;
    }
    internal static float Hit(in Face t,Vector3 p,Vector3 d,float r,float end)
    {
        Vector3 n=Cross(t.B-t.A,t.C-t.A);
        float unit=n.LengthSquared();
        if(unit<1e-16f)return end;
        n/=MathF.Sqrt(unit);
        float dist=Dot(n,p-t.A),angle=Dot(n,d);
        if(Math.Abs(dist)<=r)
        {
            if(Inside(p,t,n))return 0;
        }
        else
        {
            if(angle*dist>=0)return end;
            float along=(MathF.CopySign(r,dist)-dist)/angle;
            if(along>=end)return end;
            if(Inside(p+d*along,t,n))return along;
        }
        if(r==0)return end;
        double rr=(double)r*r;
        double speed2=Wide(d,d);
        end=Edge(p-t.A,d,t.B-t.A,rr,speed2,end);
        end=Edge(p-t.B,d,t.C-t.B,rr,speed2,end);
        return Edge(p-t.C,d,t.A-t.C,rr,speed2,end);
    }

    public float Trace(Vector3 start,Vector3 direction,float stop,float radius)
    {
        if(stop<=0)return 0;
        Probes++;
        Span<int> stack=stackalloc int[96];
        Span<float> pending=stackalloc float[96];
        Vector3 pad=new(radius);
        foreach(var part in parts)
        {
            var pose=ToRest[part.Slot];
            var p=Transform(start,pose);
            var d=Normalize(TransformNormal(direction,pose));
            var inv=new Vector3(Invert(d.X),Invert(d.Y),Invert(d.Z));
            if(Overlap(part.Bvh[0],p,inv,pad,stop)>=stop)continue;
            int cursor=0;
            stack[0]=0;
            pending[0]=0;
            while(cursor>=0)
            {
                int i=stack[cursor];
                if(pending[cursor--]>=stop)continue;
                ref readonly Box b=ref part.Bvh[i];
                int j=b.Index;
                if(b.Count>0)
                {
                    for(int k=j;k<j+b.Count;k++)
                    {
                        stop=Hit(part.Mesh[k],p,d,radius,stop);
                        if(stop==0)return 0;
                    }
                    continue;
                }
                float a=Overlap(part.Bvh[j],p,inv,pad,stop);
                float z=Overlap(part.Bvh[j+1],p,inv,pad,stop);
                int k0=j,k1=j+1;
                if(a<z){(a,z)=(z,a); (k0,k1)=(k1,k0);}
                if(a<stop){stack[++cursor]=k0;pending[cursor]=a;}
                if(z<stop){stack[++cursor]=k1;pending[cursor]=z;}
            }
        }
        return stop;
    }
}
