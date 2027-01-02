// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Collections.Generic;
using System.Numerics;
namespace Demeisen.Chaos;

// Surface-only placement. Read real skin contacts after motion blending. The
// simulation retains the same ground anchor, turn rate, colliders and orders.
internal sealed partial class Footing {
    readonly record struct Weight(int Index,Vector3 Local,float Amount,bool Final);
    readonly Weight[] weights;
    readonly int joints,points,counter;
    readonly float radius;
    internal int Samples=>points;
    Footing(string data,int centre,float reach){
        using var stream=new MemoryStream(Convert.FromBase64String(data),false);
        using var read=new BinaryReader(stream);
        joints=read.ReadUInt16();points=read.ReadUInt16();counter=centre;radius=reach;
        if(joints<1||joints>255||points<3||points>1024||centre<=0||centre>=joints||!(reach>.2f&&reach<10))throw new InvalidDataException("contact packet");
        var wr=new List<Weight>(points);
        for(int i=0;i<points;i++){
            int count=read.ReadByte();
            if(count<1||count>4)throw new InvalidDataException("contact count");
            float sum=0;
            for(int k=0;k<count;k++){
                int j=read.ReadByte();
                var p=new Vector3(read.ReadSingle(),read.ReadSingle(),read.ReadSingle());
                float t=read.ReadSingle();
                if(j>=joints||!(p.LengthSquared()<2500&&t>0&&t<=1.0001f))throw new InvalidDataException("contact");
                wr.Add(new Weight(j,p,t,k+1==count));sum+=t;
            }
            if(!(MathF.Abs(sum-1)<.00002f))throw new InvalidDataException("contact weights");
        }
        if(stream.Position!=stream.Length)throw new InvalidDataException("additional contacts");
        weights=wr.ToArray();
    }
    static class Table {internal static readonly Dictionary<string,Footing> All=Define();}
    internal static Footing Match(Recipe d){
        if(d?.Key==null||!d.Key.StartsWith("lw_",StringComparison.Ordinal))return null;
        if(!Table.All.TryGetValue(d.Key,out var contact))return null;
        if(contact.joints!=d.Bones)throw new InvalidDataException("wrong contact size");
        return contact;
    }
    internal float Read(ReadOnlySpan<Pose> pose,ReadOnlySpan<int> parent,Span<Vector3> world){
        if(parent.Length!=joints||pose.Length!=joints||parent[0]!=-1)throw new InvalidDataException("contact parent");
        Span<Matrix4x4> now=stackalloc Matrix4x4[joints];
        for(int i=0;i<joints;i++){
            ref readonly var q=ref pose[i];
            var mat=Matrix4x4.CreateFromQuaternion(q.Q);
            if(q.S!=Vector3.One)mat=Matrix4x4.CreateScale(q.S)*mat;
            mat.Translation=q.P;
            int j=parent[i];now[i]=j<0?mat:mat*now[j];
        }
        int n=0;
        float low=float.PositiveInfinity;
        var pos=Vector3.Zero;
        foreach(ref readonly var k in weights.AsSpan()){
            pos+=Vector3.Transform(k.Local,now[k.Index])*k.Amount;
            if(!k.Final)continue;
            low=MathF.Min(low,pos.Y);
            if(!world.IsEmpty)world[n++]=pos;
            pos=Vector3.Zero;
        }
        return low;
    }
    internal void Settle(Pose[] pose,int[] parent){
        float y=Read(pose,parent,default);
        if(!(y>-.66f&&y<.64f))return;
        ref var p=ref pose[0];
        p=new Pose(p.P+Vector3.UnitY*(.0035f-y),p.Q,p.S);
    }
    internal bool Fit(in Slope terrain,Pose[] rest,int[] parents,Pose[] result){
        if(!terrain.Ready||terrain.Sweep(radius)!=1||rest==result||rest.Length!=joints||result.Length!=joints)return false;
        Vector3 n=terrain.Normal(Vector3.Zero,radius);
        float slope=MathF.Sqrt(n.X*n.X+n.Z*n.Z);
        if(!(slope<.385f))return false;
        // Normalised shortest arc about the point on the ground. Cap the ankle
        // angle. The torso counters most of the slope rather than attacking skyward.
        n=Vector3.Normalize(Vector3.UnitY+(n-Vector3.UnitY)*MathF.Min(1,.22f/MathF.Max(slope,1e-6f)));
        var tilt=Quaternion.Normalize(new Quaternion(n.Z,0,-n.X,1+n.Y));
        Span<Vector3> support=stackalloc Vector3[points];
        Read(rest,parents,support);
        float lowering=3f,scatter=0;
        foreach(ref readonly var vertex in support){
            Vector3 placed=Vector3.Transform(vertex,tilt);
            float h=terrain.At(placed);
            if(!float.IsFinite(h))return false;
            float limit=MathF.Abs(Vector3.Dot(n,new Vector3(placed.X,h,placed.Z)));
            scatter=MathF.Max(limit,scatter);
            lowering=MathF.Min(lowering,placed.Y-h);
        }
        if(!(scatter<1.25f&&MathF.Abs(lowering)<.82f))return false;
        rest.CopyTo(result,0);
        ref var a=ref result[0];
        a=new Pose(Vector3.Transform(a.P,tilt)+Vector3.UnitY*(.0035f-lowering),Quaternion.Normalize(tilt*a.Q),a.S);
        Quaternion up=Quaternion.Identity;
        for(int i=parents[counter];i>=0;i=parents[i])up=result[i].Q*up;
        ref var v=ref result[counter];
        var level=Quaternion.Slerp(Quaternion.Identity,Quaternion.Conjugate(tilt),.64f);
        var local=Quaternion.Conjugate(up)*level*up;
        v=new Pose(v.P,Quaternion.Normalize(local*v.Q),v.S);
        return true;
    }
}
