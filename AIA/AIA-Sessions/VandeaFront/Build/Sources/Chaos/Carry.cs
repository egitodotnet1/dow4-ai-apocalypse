// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Linq;
using System.Numerics;
using static System.Numerics.Vector3;
namespace Demeisen.Chaos;

// Handle a long weapon after action, travel and recoil have mixed. Only the elbow
// branch moves. In Gladius rigs the fingers and firearm may be siblings, so rotate
// their common local frame too. All distances are unscaled model metres.
internal sealed record Carry(int elbow,int[] cluster,int socket,float[][] corners,float[] rise,float floor=.175f) {
    internal bool Fits(Equipment k)=>
        k.parts.Count(p=>p.joint==socket)==1&&(k.edge!=null||k.muzzles.Any(n=>n.joint==socket))&&floor>=.08f&&floor<.2f&&
        cluster.Length>0&&cluster.Length<16&&cluster.Contains(elbow)&&cluster.Distinct().Count()==cluster.Length&&
        cluster.All(i=>(uint)i<(uint)k.joints)&&rise.Length==3&&rise.All(v=>Math.Abs(v)<1.001f)&&corners.Length is >0 and <=160&&
        corners.All(x=>x.Length==3&&x.All(a=>MathF.Abs(a)<10f));

    internal static (Vector3 P,Quaternion Q) Frame(Pose[] x,int[] parent,int id){
        Vector3 p=Zero;Quaternion q=Quaternion.Identity;
        for(int j=id;j>=0;j=parent[j]){
            p=x[j].P+Transform(p,x[j].Q);
            q=x[j].Q*q;
        }
        return(p,Quaternion.Normalize(q));
    }
    internal float Low(Pose[] data,int[] parent){
        var (offset,q)=Frame(data,parent,socket);
        Vector3 axis=Transform(UnitY,Quaternion.Conjugate(q));
        float y=float.MaxValue;
        foreach(var v in corners)y=MathF.Min(y,v[0]*axis.X+v[1]*axis.Y+v[2]*axis.Z);
        return y+offset.Y;
    }
    // For a corner below the limit, solve the smallest positive rotation of
    // the forearm around its pivot. The planar height is h + a cos t + b sin t.
    // No frame history or per-frame allocations, including on LOD transitions.
    internal float Bend(Pose[] data,int[] parent){
        float min=floor;
        var (offset,q)=Frame(data,parent,socket);
        var (pivot,baseQ)=Frame(data,parent,parent[elbow]);
        Vector3 joint=pivot+Transform(data[elbow].P,baseQ);
        var v=offset-joint;
        Vector3 up=Transform(UnitY,Quaternion.Conjugate(q));
        float y=float.MaxValue;
        Vector3 lowest=Zero;
        foreach(var u in corners){
            var pt=new Vector3(u[0],u[1],u[2]);
            float a=Dot(pt,up);
            if(a<y){y=a;lowest=pt;}
        }
        if(y+offset.Y>=min)return 0;
        // Use the gun's dorsal plane to carry it forward when its tip points down.
        Vector3 dorsal=Transform(new Vector3(rise[0],rise[1],rise[2]),q);
        Vector3 direction=v+Transform(lowest,q)+dorsal*1.22f;
        direction.Y=0;
        if(direction.LengthSquared()<.0001f)direction=UnitZ;
        direction=Normalize(direction);
        Vector3 plane=Transform(direction,Quaternion.Conjugate(q));
        float reach=Dot(v,direction);
        float turn=0f;
        foreach(var u in corners){
            var pt=new Vector3(u[0],u[1],u[2]);
            float a=Dot(pt,up)+v.Y;
            if(joint.Y+a>=min)continue;
            float b=Dot(pt,plane)+reach;
            float radius=MathF.Sqrt(a*a+b*b);
            float start=MathF.Atan2(b,-a);
            float end=MathF.Acos(Math.Clamp((joint.Y-min)/MathF.Max(.001f,radius),-1,1));
            turn=MathF.Max(turn,end-start);
        }
        turn=Math.Clamp(turn,0,1.4f);
        var fix=Quaternion.CreateFromAxisAngle(Cross(direction,UnitY),turn);
        var local=Quaternion.Normalize(Quaternion.Conjugate(baseQ)*fix*baseQ);
        var pin=data[elbow].P;
        foreach(int j in cluster){
            var old=data[j];
            data[j]=new Pose(pin+Transform(old.P-pin,local),Quaternion.Normalize(local*old.Q),old.S);
        }
        return turn;
    }
}
