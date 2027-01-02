// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.Chaos;

// Mesh-specific contact after the player has applied all action blends. The
// support points are expressed in local joint coordinates, including weight.
// No raycasts and no per-frame allocations. All displacements are model-local.
internal static partial class Ground {
    readonly record struct Influence(int Bone,Vector4 Offset,bool Last);
    internal static bool BlueRig(Recipe d)=>d.Bones==39&&(
        d.Key=="blue"&&string.Equals(d.MeshDigest,BlueMesh,StringComparison.OrdinalIgnoreCase)||
        d.Key=="shadow"&&string.Equals(d.MeshDigest,ShadowMesh,StringComparison.OrdinalIgnoreCase));
    internal static bool FlamerRig(Recipe d)=>d.Key=="flamer"&&d.Bones==22&&
        string.Equals(d.MeshDigest,FlamerMesh,StringComparison.OrdinalIgnoreCase);
    static void Limit(Pose[] pose,int index,Quaternion previous,float seconds,float radians){
        var next=pose[index];
        float maximum=radians*seconds;
        float dot=MathF.Min(1,MathF.Abs(Quaternion.Dot(previous,next.Q)));
        if(maximum>=MathF.PI||dot>=MathF.Cos(maximum*.5f))return;
        float phase=maximum/(2f*MathF.Acos(dot));
        var q=Quaternion.Normalize(Quaternion.Slerp(previous,next.Q,phase));
        pose[index]=new Pose(next.P,q,next.S);
    }
    // These joints cross the shortest-arc boundary in mixtures of the donor
    // spin, shout and melee clips. Bounds exceed the source's single-clip rates.
    internal static void Continue(Pose[] pose,Quaternion[] prior,float dt){
        for(int i=0;i<Loose.Length;i++){
            int j=Loose[i];
            Limit(pose,j,prior[i],dt,Rates[i]);
            prior[i]=pose[j].Q;
        }
    }
    static readonly int[] Loose={0,18,23,28,30,38};
    static readonly float[] Rates={14,33,21,29,22,21};
    internal static Quaternion[] Start(Pose[] pose){
        var previous=new Quaternion[Loose.Length];
        for(int j=0;j<Loose.Length;j++)previous[j]=pose[Loose[j]].Q;
        return previous;
    }
    internal static void Plant(Pose[] pose,int[] parents,bool blue,bool shadow=false){
        var samples=blue?(shadow?Shadow:Blue):Flamer;
        Span<Vector4> height=stackalloc Vector4[pose.Length];
        for(int j=0;j<pose.Length;j++){
            var basis=parents[j]<0?new Vector4(0,1,0,0):height[parents[j]];
            var y=new Vector3(basis.X,basis.Y,basis.Z);
            var p=pose[j];
            height[j]=new Vector4(Vector3.Transform(y,Quaternion.Conjugate(p.Q))*p.S,basis.W+Vector3.Dot(y,p.P));
        }
        float floor=blue?.005f:.076f,low=floor,value=0;
        foreach(var f in samples){
            value+=Vector4.Dot(height[f.Bone],f.Offset);
            if(f.Last){low=MathF.Min(low,value);value=0;}
        }
        if(low>=floor)return;
        var root=pose[0];
        pose[0]=new Pose(root.P+Vector3.UnitY*(floor-low),root.Q,root.S);
    }
}
