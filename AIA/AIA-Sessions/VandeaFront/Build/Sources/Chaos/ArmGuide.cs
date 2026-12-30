// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.Chaos;

// The four single-clip curves already have clearance. During a transition,
// sample the shafts, palms, tongue and horns in model space. A short arc at
// the shoulder, elbow and wrist keeps the second arm outside the first.
// Nothing here moves the root, retimes a clip or changes a firing event.
internal static partial class ArmBank {
    readonly record struct Joint(Vector3 P,Quaternion R){
        internal Vector3 At(float x,float y=0,float z=0)=>P+Vector3.Transform(new Vector3(x,y,z),R);
        internal Joint Step(in Pose p)=>new(P+Vector3.Transform(p.P,R),Q(R,p.Q));
        internal Vector3 ModelY=>Vector3.Transform(Vector3.UnitY,Quaternion.Conjugate(R));
    }
    static float Near(ReadOnlySpan<Vector3> first,ReadOnlySpan<Vector3> second,float inner,float limit){
        float d=limit*limit;
        foreach(var a in first)foreach(var b in second)d=MathF.Min(d,Vector3.DistanceSquared(a,b));
        if(d>=limit*limit)return 0;
        float t=MathF.Min(1,(limit-MathF.Sqrt(d))/(limit-inner));
        return t*t*(3-2*t);
    }
    static void Rotate(Span<Pose> pose,int joint,Vector3 axis,float degrees,float elbow=0,float wrist=0){
        if(MathF.Abs(degrees)<.000001f)return;
        float angle=degrees*(MathF.PI/180);
        var a=pose[joint].Q;
        Put(pose,joint,Q(Quaternion.CreateFromAxisAngle(axis,angle),a));
        if(elbow==0&&wrist==0)return;
        axis=Vector3.Transform(axis,Quaternion.Conjugate(a));
        var b=pose[joint+1].Q;
        if(elbow!=0)Put(pose,joint+1,Q(Quaternion.CreateFromAxisAngle(axis,elbow*angle),b));
        if(wrist==0)return;
        axis=Vector3.Transform(axis,Quaternion.Conjugate(b));
        Put(pose,joint+2,Q(Quaternion.CreateFromAxisAngle(axis,wrist*angle),pose[joint+2].Q));
    }
    static void Upper(Span<Vector3> dots,ReadOnlySpan<Pose> p,Joint chest,bool right){
        int n=right?23:19;
        var a=chest.Step(p[n]);
        dots[0]=a.At(-.18f);dots[1]=a.At(-.36f);dots[2]=a.At(-.55f);dots[3]=a.At(-.72f);
        var b=a.Step(p[n+1]);
        dots[4]=b.At(-.16f);dots[5]=b.At(-.34f);dots[6]=b.At(-.51f);dots[7]=b.At(right?-.67f:-.64f);
        var c=b.Step(p[n+2]);
        dots[8]=c.At(right?-.16f:-.15f,.055f);dots[9]=c.At(right?-.34f:-.33f,.055f);
        if(!right)return;
        var d=c.Step(p[n+3]);
        dots[10]=d.At(-.12f);dots[11]=d.At(-.26f);
    }
    static void Lower(Span<Vector3> dots,ReadOnlySpan<Pose> p,Joint back,bool right){
        int n=right?33:36;
        int side=right?1:-1;
        var a=back.Step(p[n]);
        dots[0]=a.At(.29f*side);dots[1]=a.At(.48f*side);dots[2]=a.At(.66f*side);
        var b=a.Step(p[n+1]);
        dots[3]=b.At(.1f*side,-.05f);dots[4]=b.At(.3f*side,-.05f);dots[5]=b.At(.5f*side,-.05f);
        var c=b.Step(p[n+2]);float z=right?-.04f:0;
        dots[6]=c.At(.06f*side,.02f,z);dots[7]=c.At(.24f*side,.02f,z);
        dots[8]=c.At(.42f*side,.02f,z);dots[9]=c.At(.57f*side,.02f,z);
    }
    static float Horn(Joint head,ReadOnlySpan<Vector3> arm,int side){
        Span<Vector3> edge=stackalloc Vector3[4]{
            head.At(.09f,-.08f,.43f*side),head.At(.18f,-.05f,.5f*side),
            head.At(.26f,.07f,.46f*side),head.At(.30f,.22f,.39f*side)};
        return Near(arm[..6],edge,.17f,side==1?.29f:.28f);
    }
    internal static void Guide(Span<Pose> p,float move,float weight,ActionId role,bool blue){
        float action=4*weight*(1-weight);
        float blend=MathF.Max(action,4*move*(1-move)*(1-weight));
        if(blend<=.00001f)return;
        float strike=role==ActionId.Strike?action:0;
        var root=new Joint(p[0].P,p[0].Q);
        var back=root.Step(p[12]).Step(p[13]).Step(p[14]);
        var chest=back.Step(p[15]);
        var head=chest.Step(p[16]);var jaw=head.Step(p[17]);var tongue=jaw.Step(p[18]);
        Span<Vector3> mouth=stackalloc Vector3[5]{
            jaw.At(-.38f,-.04f,.08f),jaw.At(-.46f,-.04f,.08f),
            tongue.At(-.12f),tongue.At(-.22f),tongue.At(-.30f)};
        Span<Vector3> left=stackalloc Vector3[10];
        Span<Vector3> right=stackalloc Vector3[12];
        Span<Vector3> lower=stackalloc Vector3[10];
        Upper(left,p,chest,false);Upper(right,p,chest,true);
        float side=0;
        if(!blue&&strike>0){
            side=Horn(head,left,1)*strike;
            Rotate(p,19,Vector3.UnitX,38*side,-1);
            float away=Horn(head,right,-1)*strike;
            if(away>0){
                Rotate(p,23,chest.ModelY,12*away);
                Upper(right,p,chest,true);
            }
        }
        float outwards=Near(left,mouth,.14f,.33f)*(blend-side);
        if(outwards>0||side>0){
            Rotate(p,19,Vector3.UnitX,(blue?12:21)*outwards);
            Upper(left,p,chest,false);
        }
        Lower(lower,p,back,false);
        Rotate(p,36,Vector3.UnitY,(blue?12:18)*blend*Near(left,lower,.19f,.35f),1);
        Lower(lower,p,back,true);
        if(blue){
            float arc=Near(right,lower,.26f,.50f)*MathF.Min(1,3.9f*blend);
            var axis=new Vector3(-10,-17,-10);
            Rotate(p,33,Vector3.Normalize(axis),axis.Length()*arc,.30f,1.75f);
        }else{
            float arc=Near(right,lower,.18f,.40f)*MathF.Min(1,2*blend);
            var axis=new Vector3(0,-11,-7);
            Rotate(p,33,Vector3.Normalize(axis),axis.Length()*arc,.8f);
        }
    }
}
