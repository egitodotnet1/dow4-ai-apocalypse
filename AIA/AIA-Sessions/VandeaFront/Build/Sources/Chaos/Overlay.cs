// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.Chaos;

internal static class Overlay {
    static Quaternion ParentRotation(int[] parents,Pose[] poses,int j){
        var q=Quaternion.Identity;
        for(int p=parents[j];p>=0;p=parents[p])q=poses[p].Q*q;
        return Quaternion.Normalize(q);
    }
    // Rebase the two poses in the local space of the moving spine. Flat rigs
    // need the same rotating frame for every shoulder, finger, gun and muzzle.
    static Pose Relative(in Pose a,in Pose b,Quaternion inverse)=>
        new Pose(Vector3.Transform(b.P-a.P,inverse),Quaternion.Normalize(inverse*b.Q),b.S);
    public static void Mix(Pose[] dst,Pose[] action,int[] parents,Recipe d,float amount,float moving,bool firing){
        if(amount<=0)return;
        if(d.Mask.Length==0||moving<=0){
            for(int j=0;j<dst.Length;j++)dst[j]=Pose.Mix(dst[j],action[j],amount);
            return;
        }
        float planted=amount*(1-moving);
        if(d.Pivot>=0){
            Pose a=dst[d.Pivot],b=action[d.Pivot];
            var invA=Quaternion.Conjugate(a.Q);var invB=Quaternion.Conjugate(b.Q);
            var pivot=new Pose(Vector3.Lerp(a.P,b.P,planted),Quaternion.Normalize(Quaternion.Slerp(a.Q,b.Q,amount)),Vector3.Lerp(a.S,b.S,amount));
            for(int j=0;j<dst.Length;j++){
                if(d.Mask[j]!=2)continue;
                if(j==d.Pivot){dst[j]=pivot;continue;}
                Pose relative=Pose.Mix(Relative(a,dst[j],invA),Relative(b,action[j],invB),amount);
                dst[j]=new Pose(pivot.P+Vector3.Transform(relative.P,pivot.Q),Quaternion.Normalize(pivot.Q*relative.Q),relative.S);
            }
        }else{
            // Compute each branch before changing its ancestor. Retain the authored
            // leg motion. For shooting, counter the pelvis turn at the spine.
            for(int j=0;j<dst.Length;j++){
                if(d.Mask[j]!=2)continue;
                Pose a=dst[j],b=action[j];
                var aim=b.Q;
                if(firing){
                    Quaternion q=Quaternion.Conjugate(ParentRotation(parents,dst,j))*ParentRotation(parents,action,j);
                    aim=Quaternion.Slerp(b.Q,Quaternion.Normalize(q*b.Q),moving);
                }
                dst[j]=new Pose(Vector3.Lerp(a.P,b.P,planted),Quaternion.Normalize(Quaternion.Slerp(a.Q,aim,amount)),Vector3.Lerp(a.S,b.S,amount));
            }
        }
        for(int j=0;j<dst.Length;j++){
            if(d.Mask[j]==2)continue;
            dst[j]=Pose.Mix(dst[j],action[j],d.Mask[j]==0?planted:amount);
        }
    }
}
