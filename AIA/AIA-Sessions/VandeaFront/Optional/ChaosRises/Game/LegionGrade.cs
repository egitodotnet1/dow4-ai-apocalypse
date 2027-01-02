// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Support fitted against the actual North Vandea render triangles. Local to the
// leased skinned model. No orders, target, damage, navigation or collider writes.
using System;
using System.Numerics;
using static System.MathF;
using V=System.Numerics.Vector3;
using H=System.Numerics.Vector2;
using Q=System.Numerics.Quaternion;
namespace Demeisen.Chaos;
internal readonly struct Slope {
    readonly Func<H,float> sample;
    readonly H eye,forward,right;
    readonly float free,inv;
    public readonly float Zero;
    public readonly bool Ready;
    internal Slope(Func<H,float> height,H origin,H ahead,float scale,float anchor){
        sample=height;eye=origin;Zero=float.NaN;Ready=false;
        if(height==null||!(scale>=.45f&&scale<=2.4f&&ahead.LengthSquared()>.9f&&
            Abs(origin.X)<1885f&&Abs(origin.Y)<1885f))return;
        forward=H.Normalize(ahead)*scale;
        right=new H(-forward.Y,forward.X);
        inv=1/scale;
        Zero=sample(eye);
        free=anchor;
        Ready=Abs(anchor-Zero)<.105f*scale;
    }
    internal float At(float x,float z)=>(sample(eye+x*right+z*forward)-free)*inv;
    internal float At(V p)=>At(p.X,p.Z);
    internal V Normal(V p,float r){
        float dx=(At(p.X+r,p.Z)-At(p.X-r,p.Z))/(2*r);
        float dz=(At(p.X,p.Z+r)-At(p.X,p.Z-r))/(2*r);
        return new V(-dx,1,-dz);
    }
    internal int Sweep(float reach){
        // Skip a level patch. A steep edge or a changed support can never
        // move the actor away from the normal controller pose.
        float l=At(-reach,0),r=At(reach,0),f=At(0,reach),b=At(0,-reach);
        float high=Max(Max(Abs(l),Abs(r)),Max(Abs(f),Abs(b)));
        if(!(high<.36f*reach))return -1;
        if(high>.00005f)return 1;
        float low=Max(Max(Abs(At(reach,reach)),Abs(At(-reach,reach))),
                       Max(Abs(At(reach,-reach)),Abs(At(-reach,-reach))));
        if(!(low<.51f*reach))return -1;
        return low>.00005f?1:0;
    }
}
internal sealed partial class LegionSole {
    readonly struct Joint {
        internal readonly V P;
        internal readonly Q Q;
        internal Joint(V p,Q q){P=p;Q=q;}
        internal Joint Add(in Pose local)=>new(P+V.Transform(local.P,Q),Quaternion.Normalize(Q*local.Q));
        internal Pose Relative(in Joint baseFrame){
            var inv=Quaternion.Conjugate(baseFrame.Q);
            return new Pose(V.Transform(P-baseFrame.P,inv),Quaternion.Normalize(inv*Q),V.One);
        }
        internal V Pose(in Vector4 pin)=>V.Transform(new V(pin.X,pin.Y,pin.Z),Q)+P*pin.W;
    }
    static Q Point(V a,V b){
        float length=Sqrt(a.LengthSquared()*b.LengthSquared());
        float d=length+V.Dot(a,b);
        return d>.000001f?Q.Normalize(new Q(V.Cross(a,b),d)):Q.Identity;
    }
    static float EaseIn(float t){
        t=Math.Clamp(t,0,1);return t*t*(3-2*t);
    }
    struct Step {
        internal readonly int Hip;
        internal readonly V A;
        internal readonly Q Tilt;
        internal float Flat,Required,Reach;
        internal Step(int j,ReadOnlySpan<Joint> joints,in Slope ground,float radius){
            Hip=j;
            A=joints[j+2].P;
            var nm=ground.Normal(A,radius);
            Tilt=Point(V.UnitY,nm);
            Flat=Required=100;
            Reach=0;
        }
        internal Step(ReadOnlySpan<Joint> pose,int hand,float lift){
            Hip=hand-2;A=pose[hand].P;Tilt=Q.Identity;Reach=lift;Flat=Required=100;
        }
        internal void See(V pos,in Slope slope,bool rotate){
            // Never force the swing or the toes to touch. Preserve the
            // local gap under each individual foot, including mid stride.
            Flat=Min(Flat,pos.Y);
            if(rotate)pos=A+V.Transform(pos-A,Tilt);
            float clearance=pos.Y-slope.At(pos);
            Required=Min(Required,clearance);
        }
        internal int Prepare(float limit){
            if(!(Abs(Required-Flat)<limit&&Flat>-.12f&&Flat<2.6f&&Tilt.W>.98f))return -1;
            Reach=(Flat-Required);
            return 1;
        }
        internal float Drop(ReadOnlySpan<Joint> body){
            V u=body[Hip].P,m=body[Hip+1].P,v=A+V.UnitY*Reach-u;
            float span=V.Distance(u,m)+V.Distance(m,A);
            if(!(span>.2f))return 0;
            float allowed=span*1.012f;
            float up=Sqrt(Max(.05f,allowed*allowed-v.X*v.X-v.Z*v.Z));
            return Max(0,-v.Y-up);
        }
        internal float Solve(ReadOnlySpan<Joint> body,ReadOnlySpan<Joint> placed,Pose[] pose,int[] parents){
            int j=Hip;
            V hip=placed[j].P;
            V a=body[j+1].P-body[j].P,b=A-body[j+1].P;
            V aim=A+V.UnitY*Reach;
            V to=aim-hip,old=a+b;
            float len=to.Length(),span=old.Length();
            if(!(len>.04f&&span>.04f))return float.NaN;
            V f=to/len,e=old/span;
            float proj=V.Dot(e,a);
            V side=V.Transform(a-e*proj,Point(e,f));
            // Bend in the existing knee plane. Avoid flipping or stretching
            // vertically aligned joints at the end of stance.
            float l=a.Length(),r=b.Length();
            float xc=(len*len+l*l-r*r)/(2*len);
            xc=Math.Clamp(xc,proj-.18f*span,proj+.18f*span);
            float want2=Max(0f,l*l-xc*xc);
            float side2=side.LengthSquared(),damp=.025f*span;
            float gain=Sqrt((want2+damp*damp)/(side2+damp*damp));
            gain=Math.Clamp(gain,.35f,2.4f);
            V k=hip+f*xc+side*gain;
            V upper=k-hip,lower=aim-k;
            var thigh=new Joint(hip,Point(a,upper)*body[j].Q);
            var shin=new Joint(k,Point(b,lower)*body[j+1].Q);
            var boot=new Joint(aim,Tilt*body[j+2].Q);
            pose[j]=thigh.Relative(placed[parents[j]]);
            pose[j+1]=shin.Relative(thigh);
            pose[j+2]=boot.Relative(shin);
            return Max(Abs(upper.Length()-l),Abs(lower.Length()-r));
        }
    }
    sealed partial class Set {
        internal void Measure(ReadOnlySpan<Joint> pose,in Slope ground,ref Step l,ref Step r,bool tilt){
            int mid=r.Hip;
            foreach(ref readonly var pin in rigid.AsSpan()){
                V p=pose[pin.Joint].Pose(pin.At);
                if(pin.Joint<mid)l.See(p,ground,tilt);else r.See(p,ground,tilt);
            }
            V v=default;float side=0;
            foreach(ref readonly var pin in blend.AsSpan()){
                v+=pose[pin.Joint].Pose(pin.At);
                if(pin.Joint<mid)side+=pin.At.W;
                if(pin.Last==0){
                    if(side>=.5f)l.See(v,ground,tilt);else r.See(v,ground,tilt);
                    side=0;v=default;
                }
            }
        }
        internal float Gap(ReadOnlySpan<Joint> pose,in Slope ground){
            float low=100;
            foreach(ref readonly var pin in rigid.AsSpan()){
                V p=pose[pin.Joint].Pose(pin.At);
                low=Min(low,p.Y-ground.At(p));
            }
            V v=default;
            foreach(ref readonly var pin in blend.AsSpan()){
                v+=pose[pin.Joint].Pose(pin.At);
                if(pin.Last!=0)continue;
                low=Min(low,v.Y-ground.At(v));v=default;
            }
            return low;
        }
    }
    static void Decode(Pose[] pose,int[] parents,Span<Joint> body){
        for(int i=0;i<pose.Length;i++){
            int p=parents[i];
            ref readonly var q=ref pose[i];
            body[i]=p<0?new Joint(q.P,q.Q):body[p].Add(q);
        }
    }
    static void Offset(Pose[] pose,int[] parents,ReadOnlySpan<Joint> body,int j,float dh,float sweep){
        Shift(pose,j,V.Transform(new V(0,dh,sweep*dh),Q.Conjugate(body[parents[j]].Q)));
    }
    void Trail(Pose[] pose,int[] parents,ReadOnlySpan<Joint> body,in Slope ground){
        if(rear==null)return;
        float lift=Math.Clamp(.009f-rear.Gap(body,ground),0,.3f);
        if(edge==1){
            float fore=Math.Clamp(.009f-front.Gap(body,ground),0,.3f);
            V y=V.Transform(V.UnitY,Q.Conjugate(body[6].Q)),z=V.Transform(V.UnitZ,Q.Conjugate(body[6].Q));
            if(lift>0){
                float k=lift*1.51f;
                Strip(pose,7,y,-z,k);Strip(pose,21,y,-z,k);Strip(pose,26,y,-z,k);
            }
            if(fore>0){float k=fore*1.51f;Strip(pose,12,y,z,k);Strip(pose,31,y,z,k);}
        }else if(lift>0){
            if(edge==2)for(int j=43;j<47;j++)Offset(pose,parents,body,j,lift*1.11f,-.1f);
            else if(edge==3){
                Offset(pose,parents,body,9,lift*1.14f,-.14f);
                Offset(pose,parents,body,12,lift*1.14f,-.14f);
            }else if(edge==4)Offset(pose,parents,body,10,lift,0);
        }
    }
    sealed class Edge {
        internal readonly int N,Hand,Pair;
        internal readonly Set Shape;
        internal Edge(int count,int hand,int pair,string source){
            N=count;Hand=hand;Pair=pair;
            using var b=new System.IO.BinaryReader(new System.IO.MemoryStream(Convert.FromBase64String(source),false));
            Shape=new Set(b,N);
            if(b.BaseStream.Position!=b.BaseStream.Length||Hand>=N||Pair>=N)
                throw new System.IO.InvalidDataException("Edge contact");
        }
        internal void Clear(in Slope ground,ReadOnlySpan<Joint> frame,Pose[] pose,int[] parents){
            if(Hand<2||N!=frame.Length)return;
            float delta=.021f-Shape.Gap(frame,ground);
            if(!(delta>0&&delta<.26f))return;
            float amount=delta<.02f?delta*delta/.04f:delta-.01f;
            // Translate the grip with a two-link arm. The wrist turns back
            // by the elbow correction, so the barrel keeps its world axis.
            var arm=new Step(frame,Hand,amount);
            arm.Solve(frame,frame,pose,parents);
            if(Pair>=2){
                var pair=new Step(frame,Pair,amount);
                pair.Solve(frame,frame,pose,parents);
            }
        }
    }
    static class Contacts {
        internal static readonly System.Collections.Generic.Dictionary<string,Edge> Edges=Guards();
    }
    // Writes only the caller's independent display buffer. False means use
    // the original animation, even on a partial failure late in placement.
    internal bool Match(in Slope ground,Pose[] source,int[] parents,Pose[] posed,string bodyKey,string kit,out float jointError,out float lower){
        jointError=lower=0;
        bool iron=count<=23;
        if(!ground.Ready||source==posed||posed.Length!=count||source.Length!=count||parents.Length!=count||
           ground.Sweep(iron?2.7f:1.32f)!=1)return false;
        var (one,two)=count switch{
            22=>(12,17),23 when parents[17]==16=>(17,20),23=>(13,18),56=>(14,21),71=>(17,36),_=>(7,11)};
        if(parents[one+2]!=one+1||parents[two+2]!=two+1||parents[one+1]!=one||parents[two+1]!=two)return false;
        Span<Joint> body=stackalloc Joint[count];
        Span<Joint> next=stackalloc Joint[count];
        Decode(source,parents,body);
        float radius=iron?.65f:.28f,limit=iron?.49f:.29f;
        var l=new Step(one,body,ground,radius);
        var r=new Step(two,body,ground,radius);
        boots.Measure(body,ground,ref l,ref r,true);
        if(l.Prepare(limit)<0||r.Prepare(limit)<0)return false;
        lower=Min(iron?.23f:.138f,Max(l.Drop(body),r.Drop(body)));
        source.CopyTo(posed,0);
        if(lower>0)Shift(posed,0,-V.UnitY*lower);
        Decode(posed,parents,next);
        int passes=iron||edge==1?3:2;
        for(int i=0;i<passes;i++){
            jointError=Max(l.Solve(body,next,posed,parents),r.Solve(body,next,posed,parents));
            if(!(jointError<(iron?.20f:.12f)))return false;
            if(i+1>=passes)break;
            Decode(posed,parents,next);
            float left=l.Flat,right=r.Flat;
            l.Required=r.Required=l.Flat=r.Flat=100;
            boots.Measure(next,ground,ref l,ref r,false);
            l.Flat=left;r.Flat=right;
            float a=left-l.Required,b=right-r.Required;
            if(!(Max(Abs(a),Abs(b))<.25f))return false;
            if(Max(Abs(a),Abs(b))<.00075f)break;
            l.Reach+=a;r.Reach+=b;
        }
        Contacts.Edges.TryGetValue(bodyKey,out var extra);
        Edge load=null;
        if(kit!=null)Contacts.Edges.TryGetValue(kit,out load);
        if(rear!=null||extra!=null||load!=null){
            Decode(posed,parents,next);
            if(extra!=null&&extra.N==count){
                l.Required=r.Required=100;
                extra.Shape.Measure(next,ground,ref l,ref r,false);
                if(iron)boots.Measure(next,ground,ref l,ref r,false);
                // An overlapping hip or shin plate can touch before the ankle
                // on the uphill side. The seat stays inside the thigh casing.
                float dl=Math.Clamp(.0038f-l.Required,0,.093f);
                float dr=Math.Clamp(.0038f-r.Required,0,.093f);
                if(dl>0)Offset(posed,parents,next,one,dl,0);
                if(dr>0)Offset(posed,parents,next,two,dr,0);
            }
            Trail(posed,parents,next,ground);
            load?.Clear(ground,next,posed,parents);
        }
        return true;
    }
}
