// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.Chaos;

// A change of shortest quaternion arc partway through a crossfade can make a
// turning flier flip. Choose the continuous branch near the 180 degree seam.
// Do not modify the track, trigger, authored action duration or movement clock.
internal sealed class Momentum {
    readonly Pose[] before;
    readonly float radians,metres;
    readonly bool shared,preferArc;
    readonly int begin,end;
    internal static Momentum Attach(Recipe d,Pose[] first){
        if(d==null)return null;
        var extent=d.Max-d.Min;
        float size=MathF.Max(extent.X,MathF.Max(extent.Y,extent.Z));
        if(first.Length!=d.Bones||size<=.01f||!float.IsFinite(size))return null;
        switch(d.Key){
            case "drake": case "screamer":case "tzherald":
                return new Momentum(first,size,9,1.62f,false,true);
            case "magister": case "lord": case "obliterator": case "undivided": case "raptor":
                return new Momentum(first,size,14,2.0f,true,false);
            case "hound": case "brute": case "spawn": case "nurglings": case "pink": case "thirster":
                return new Momentum(first,size,17,2.7f,false,true);
            case "lw_crowned":return new Momentum(first,size,27,1.5f,false,false,54,65);
            default:return null;
        }
    }
    Momentum(Pose[] initial,float size,float rad,float translation,bool collective,bool arc,int from=0,int to=-1){
        before=(Pose[])initial.Clone();radians=rad;metres=size*translation;
        shared=collective;preferArc=arc;begin=from;end=to<0?before.Length:to;
        if(end>before.Length||begin>=end)throw new ArgumentException("joint range");
    }
    internal void Mix(Pose[] current,Pose[] next,float t){
        for(int i=0;i<current.Length;i++){
            ref Pose a=ref current[i];
            ref Pose b=ref next[i];
            var c=Pose.Mix(a,b,t);
            if(preferArc&&t>.00001f&&t<.99999f&&MathF.Abs(Quaternion.Dot(before[i].Q,c.Q))<.963f){
                float dot=Quaternion.Dot(a.Q,b.Q);
                if(MathF.Abs(dot)<.65f){
                    // Use the complementary arc when it is closer to the previous
                    // visible orientation. Both alternatives share exact endpoints.
                    var other=dot>=0?Quaternion.Negate(b.Q):b.Q;
                    float alpha=MathF.Acos(-MathF.Abs(dot));
                    float p=MathF.Sin((1-t)*alpha),q=MathF.Sin(t*alpha);
                    var turn=Quaternion.Normalize(a.Q*p+other*q);
                    if(MathF.Abs(Quaternion.Dot(before[i].Q,turn))>MathF.Abs(Quaternion.Dot(before[i].Q,c.Q))+.002f)
                        c=new Pose(c.P,turn,c.S);
                }
            }
            a=c;
        }
    }
    static float Budget(in Pose a,in Pose b,float minCos,float maxAngle,float maxStep){
        float f=1f;
        float dot=MathF.Abs(Quaternion.Dot(a.Q,b.Q));
        if(dot<minCos)f=maxAngle/(2*MathF.Acos(dot));
        float d=Vector3.DistanceSquared(a.P,b.P);
        if(d>maxStep*maxStep)f=MathF.Min(f,maxStep/MathF.Sqrt(d));
        return f;
    }
    static float Burst(float age,float centre,float width){
        float x=(age-centre)/width;
        float w=MathF.Max(0f,1f-x*x);
        return w*w;
    }
    internal void Apply(Pose[] current,float dt,float lordAge=-1f){
        float budget=dt;
        if(lordAge>=0f){
            // Preserve the collective limiter and the existing long-tick ceiling.
            float pulse=Burst(lordAge,.605f,.166f)+Burst(lordAge,1.145f,.200f);
            budget=MathF.Max(dt,MathF.Min(.09f,dt*(1f+.30f*pulse)));
        }
        float maxAngle=MathF.Min(2.95f,radians*budget),maxStep=metres*budget;
        float minCos=MathF.Cos(maxAngle*.5f);
        float f=1;
        if(shared)for(int i=begin;i<end;i++)f=MathF.Min(f,Budget(before[i],current[i],minCos,maxAngle,maxStep));
        for(int i=begin;i<end;i++){
            if(!shared)f=Budget(before[i],current[i],minCos,maxAngle,maxStep);
            if(f<1)current[i]=Pose.Mix(before[i],current[i],f);
            before[i]=current[i];
        }
    }
}
