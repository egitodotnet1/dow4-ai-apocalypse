// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
using static System.MathF;
using V=System.Numerics.Vector3;
using Q=System.Numerics.Quaternion;
namespace Demeisen.Chaos;

internal sealed partial class Footing {
    // This body has two rows of independently weighted segments. Solve the
    // near-ground row in world space, retain the authored local wave and lift,
    // then bank the crowns more gently. No root motion goes back into combat.
    const int Count=48,Spine=31,Belly=Spine+Count;
    readonly struct Frame {
        internal readonly V P;
        internal readonly Q R;
        internal Frame(V pos,Q rotation){P=pos;R=rotation;}
        internal Frame Child(in Pose q)=>new(P+V.Transform(q.P,R),Q.Normalize(R*q.Q));
        internal V World(V point)=>P+V.Transform(point,R);
        internal Frame Bank(V centre,Q q,float amount)=>new(centre+V.Transform(P-centre,q)+V.UnitY*amount,Q.Normalize(q*R));
        internal Pose AsChild(in Frame parent,V size,float correction=0){
            var back=Q.Conjugate(parent.R);
            return new Pose(V.Transform(P-parent.P+V.UnitY*correction,back),Q.Normalize(back*R),size);
        }
    }
    static Q Bank(V n,float amount){
        n=V.Normalize(new V(n.X*amount,1,n.Z*amount));
        return Q.Normalize(new Q(n.Z,0,-n.X,1+n.Y));
    }
    static V Pin(V p)=>new(p.X,0,p.Z);
    static bool Safe(V n)=>n.X*n.X+n.Z*n.Z<.425f*.425f;
    // Lift only the plates touching a convex break. Compute each weighted
    // support after rotation, so a planted vertex cannot pull its neighbour
    // through an edge when the two are on different source triangles.
    bool Support(in Slope field,ReadOnlySpan<Frame> lower,Span<float> add){
        V tip=default;
        int first=-1;
        foreach(ref readonly var k in weights.AsSpan()){
            int i=k.Index-Belly;
            if((uint)i>=Count)return false;
            tip+=lower[i].World(k.Local)*k.Amount;
            if(!k.Final){first=i;continue;}
            float h=field.At(tip);
            if(!(Abs(h)<11f&&first>=0))return false;
            float error=h+.0045f-tip.Y;
            if(error>0){
                if(!(error<.34f))return false;
                add[first]=Max(add[first],error);add[i]=Max(add[i],error);
            }
            tip=default;first=-1;
        }
        return true;
    }
    internal bool Contour(in Slope field,Pose[] source,int[] parents,Pose[] output){
        if(!field.Ready||source==output||joints!=Belly+Count||counter!=3||points!=118||
           source.Length!=joints||output.Length!=joints||parents.Length!=joints||weights.Length!=2*points)return false;
        var initial=source[0];
        Frame root=new(initial.P,initial.Q);
        V average=field.Normal(default,3.72f);
        if(!Safe(average))return false;
        var basket=Pin(initial.P);
        float level=field.At(basket);
        if(!(Abs(level)<.65f))return false;

        Span<Frame> low=stackalloc Frame[Count],high=stackalloc Frame[Count];
        Span<float> add=stackalloc float[Count];
        add.Clear();
        float relief=Abs(level);
        float endLevel=0;
        Q end=Q.Identity;
        V hook=default;
        for(int i=0;i<Count;i++){
            if(parents[i+Belly]!=0||parents[i+Spine]!=0)return false;
            var foot=root.Child(source[i+Belly]);
            var peak=root.Child(source[i+Spine]);
            V point=Pin(foot.P);
            float h=field.At(point);
            var n=field.Normal(point,.74f);
            if(!(Abs(h)<11f&&Safe(n)))return false;
            relief=Max(relief,Max(Abs(h),Abs(n.X)+Abs(n.Z)));
            low[i]=foot.Bank(point,Bank(n,1),h);
            // Wider derivative at the raised edge to keep dorsal plates
            // continuous when only one of the two belly plates changes slope.
            V pad=Pin(peak.P);
            float a=field.At(pad);
            var crown=field.Normal(pad,2.2f);
            if(!(Abs(a)<11f&&Safe(crown)))return false;
            var roll=Bank(crown,.66f);
            high[i]=peak.Bank(pad,roll,a);
            if(i==Count-1){endLevel=a;end=roll;hook=pad;}
        }
        if(relief<.00004f||!Support(field,low,add))return false;
        Frame after=root.Bank(basket,Bank(average,.52f),level);
        source.CopyTo(output,0);
        output[0]=new Pose(after.P,after.R,initial.S);
        for(int i=0;i<Count;i++){
            float a=add[i];
            output[Belly+i]=low[i].AsChild(after,source[Belly+i].S,a);
            output[Spine+i]=high[i].AsChild(after,source[Spine+i].S,.38f*a);
        }
        var tip=root.Child(source[1]).Bank(hook,end,endLevel);
        output[1]=tip.AsChild(after,source[1].S);
        return true;
    }
}
