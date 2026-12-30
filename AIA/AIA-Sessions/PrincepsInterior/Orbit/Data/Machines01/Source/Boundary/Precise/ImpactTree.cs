using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// Immutable per section. Centres sorted along a Morton curve keep most nearby
// triangles together. Depth-first skip indices avoid stacks in each shot.
internal sealed class ImpactTree
{
    readonly struct Node
    {
        internal readonly Vector3 Lo,Hi;
        // A negative length is a jump to the end of this subtree.
        internal readonly int Start,Count;
        internal Node(Vector3 lo,Vector3 hi,int start,int count)
        {
            Lo=lo; Hi=hi; Start=start; Count=count;
        }
    }

    readonly Facet[] faces;
    readonly Node[] nodes;
    internal readonly int Joint;
    internal int Count => faces.Length;
    internal int Bytes => 36*faces.Length+32*nodes.Length;
    internal float Bound {get;}

    static uint Spread(uint i)
    {
        i=(i | i<<16) & 0x030000ff;
        i=(i | i<<8) & 0x0300f00f;
        i=(i | i<<4) & 0x030c30c3;
        return (i | i<<2) & 0x09249249;
    }

    static uint Cell(float value) => Spread((uint)Math.Clamp((int)value,0,1023));

    internal ImpactTree(int joint,Facet[] geometry)
    {
        if (geometry==null || geometry.Length is <1 or >180000 || joint is <0 or >33)
            throw new ArgumentException("Empty or oversized vehicle group");
        Joint=joint;
        faces=geometry;
        var lo=new Vector3(float.MaxValue);
        var hi=-lo;
        float far=0;
        foreach (ref readonly var tri in faces.AsSpan())
        {
            lo=Vector3.Min(lo,tri.Sum); hi=Vector3.Max(hi,tri.Sum);
            far=Max(far,Max(tri.A.LengthSquared(),Max(tri.B.LengthSquared(),tri.C.LengthSquared())));
        }
        if (!(far<1600)) throw new ArgumentException("Vehicle mesh bounds");
        Bound=Sqrt(far);
        var scale=new Vector3(1023.75f)/Vector3.Max(new Vector3(1e-7f),hi-lo);
        var codes=new uint[faces.Length];
        for (int i=0;i<faces.Length;i++)
        {
            var centre=(faces[i].Sum-lo)*scale;
            codes[i]=Cell(centre.X)|(Cell(centre.Y)<<1)|(Cell(centre.Z)<<2);
        }
        Array.Sort(codes,faces);
        // Each leaf holds at least four faces except for a small root.
        nodes=new Node[faces.Length/2+1];
        int next=0;
        Build(ref next,0,faces.Length);
    }

    void Build(ref int next,int first,int count)
    {
        int index=next++;
        if (count<=7)
        {
            Vector3 lo=new(float.MaxValue),hi=-lo;
            for(int i=first;i<first+count;i++)
            {
                ref readonly var f=ref faces[i];
                lo=Vector3.Min(lo,Vector3.Min(f.A,Vector3.Min(f.B,f.C)));
                hi=Vector3.Max(hi,Vector3.Max(f.A,Vector3.Max(f.B,f.C)));
            }
            nodes[index]=new Node(lo,hi,first,count);
            return;
        }
        int mid=count/2;
        Build(ref next,first,mid);
        ref readonly Node left=ref nodes[index+1];
        int rightIndex=next;
        Build(ref next,first+mid,count-mid);
        ref readonly Node right=ref nodes[rightIndex];
        nodes[index]=new Node(Vector3.Min(left.Lo,right.Lo),Vector3.Max(left.Hi,right.Hi),0,-next);
    }

    static bool Window(float a,float b,float origin,float speed,float r,ref float lo,ref float hi)
    {
        float p=a-origin-r,q=b-origin+r;
        if (Abs(speed)<1e-10f) return p<=0 && q>=0;
        float u=p/speed,v=q/speed;
        lo=Max(lo,Min(u,v));
        hi=Min(hi,Max(u,v));
        return lo<=hi;
    }

    internal float Cast(Vector3 from,Vector3 axis,float limit,float radius)
    {
        int end=nodes[0].Count<0 ? -nodes[0].Count : 1;
        float r=radius+.00016f;
        for (int i=0;i<end;)
        {
            ref readonly Node item=ref nodes[i++];
            float a=0,b=limit;
            if (!Window(item.Lo.X,item.Hi.X,from.X,axis.X,r,ref a,ref b) ||
                !Window(item.Lo.Y,item.Hi.Y,from.Y,axis.Y,r,ref a,ref b) ||
                !Window(item.Lo.Z,item.Hi.Z,from.Z,axis.Z,r,ref a,ref b))
            {
                if(item.Count<0) i=-item.Count;
                continue;
            }
            if(item.Count<0) continue;
            // Shift the cast near its entry to keep edge tests precise even
            // when the muzzle is hundreds of metres from a thin antenna.
            float baseT=Max(0,a-.0004f);
            Vector3 point=from+axis*baseT;
            for (int j=item.Start;j<item.Start+item.Count;j++)
            {
                float t=faces[j].Cast(point,axis,radius,limit-baseT);
                if (t<limit-baseT) limit=Min(limit,t+baseT);
                if (limit==0) return 0;
            }
        }
        return limit;
    }
}
