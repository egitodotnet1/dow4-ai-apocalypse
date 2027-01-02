// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.Chaos;

// Drive the two original ventral chains in model space without altering their
// hierarchy, skin, spear timing, AI intent, shot events, or contact damage.
internal sealed partial class HeraldFlow {
    readonly record struct Knot(Vector3 Point,Quaternion Aim,Vector2 Wave);
    static float Ease(float x){x=Math.Clamp(x,0,1);return x*x*(3-2*x);}
    static float Arc(float x){x=Math.Clamp(x,0,1);return x*x*x*(10+x*(-15+6*x));}
    static float Wrap(float t)=>t-MathF.Floor(t);
    static Quaternion Up(float a)=>Quaternion.CreateFromAxisAngle(Vector3.UnitY,a);
    static Vector3 Twist(Vector3 v,float yaw)=>Vector3.Transform(v,Up(yaw));
    static Quaternion Aim(Vector3 a,Vector3 b){
        float g=a.LengthSquared()*b.LengthSquared();
        if(g<1e-11f)return Quaternion.Identity;
        float w=MathF.Sqrt(g)+Vector3.Dot(a,b);
        if(w<.000001f)return Quaternion.Identity;
        return Quaternion.Normalize(new Quaternion(Vector3.Cross(a,b),w));
    }
    static Vector3 Limit(Vector3 v,float r){
        float d=v.LengthSquared();
        return d>r*r?v*(r/MathF.Sqrt(d)):v;
    }
    readonly Knot[] chain;
    readonly bool longBody;
    readonly int joint;
    readonly float radius,period,plant;
    readonly Vector3[] slide;
    readonly float[] pulse,lag;
    float clock,arc,load;
    Vector3 feed;
    float steer;
    internal static HeraldFlow Match(Recipe d,int seed){
        if(d.Key=="slherald"&&d.Bones==53)return new HeraldFlow(true,seed);
        if(d.Key=="nuherald"&&d.Bones==23)return new HeraldFlow(false,seed);
        return null;
    }
    HeraldFlow(bool tall,int seed){
        longBody=tall;
        joint=tall?31:20;
        chain=tall?Pearl:Gall;
        preceding=tall?new Quaternion[chain.Length]:null;
        radius=tall?2.81f:2.29f;
        period=tall?.679f:.681f;
        plant=tall?.453f:.492f;
        slide=new Vector3[chain.Length];pulse=new float[chain.Length];lag=new float[chain.Length];
        clock=((uint)seed*3253u&65535)/65536f;
        arc=clock;
    }
    internal void Reset(){
        load=steer=0;continuous=false;
        feed=Vector3.Zero;
        Array.Clear(slide);Array.Clear(lag);Array.Clear(pulse);
    }
    float Profile(int i)=>longBody?Ease((i-1)*.245f):1;
    float Height(int i)=>longBody?(.59f+.41f*Ease(i*.22f)):1;
    void Sweep(float dt,float stride,Vector3 movement,float yaw){
        float active=Ease((stride*period/dt-.012f)/.401f);
        float f=1-MathF.Exp(-dt/.082f);
        float origin=stride>.00001f?active/stride:0;
        feed=Vector3.Lerp(feed,movement*origin,f);
        steer+=(yaw*origin-steer)*f;
        float decay=active>load?.14f:.109f;
        load+=(active-load)*(1-MathF.Exp(-dt/decay));
        clock=Wrap(clock+stride);
        arc=Wrap(arc+stride*(longBody?.354f:.317f));
        var step=Twist(movement,-.5f*yaw);
        float relax=(1-active)*f;
        for(int i=0;i<chain.Length;i++){
            var p=chain[i].Point;
            float wave=Wrap(clock-i*(longBody?.111f:.297f));
            float pos=Math.Clamp((wave-plant)/(1-plant),0,1);
            float distance=.5f*plant-wave+Arc(pos);
            float lift=4*pos*(1-pos);
            var previous=Twist(p+slide[i],-yaw)-step;
            var goal=Twist(p,steer*distance)+Twist(feed*distance,.5f*steer*distance);
            float blend=1-MathF.Exp(-stride*lift*lift/.031f);
            slide[i]=Limit((Vector3.Lerp(previous,goal,blend)-p)*(1-relax),.30f*period);
            pulse[i]=(longBody?.063f:.083f)*lift*lift;
            float t=i/(float)(chain.Length-1);
            float span=.075f+(longBody?.207f:.099f)*t;
            float cap=.058f+.278f*t*t;
            lag[i]+=(Math.Clamp(-yaw*span/dt,-cap,cap)-lag[i])*(1-MathF.Exp(-dt/span));
        }
    }
    internal void Apply(Pose[] dst,int[] parent,float dt,float forward,float yaw,float lateral,float action){
        var travel=new Vector3(lateral,0,forward);
        float step=travel.Length()+radius*MathF.Abs(yaw);
        if(!float.IsFinite(step)||step>dt*48+.16f){Reset();return;}
        int n=Math.Clamp((int)MathF.Ceiling(MathF.Max(dt*60,step/.053f)),1,29);
        for(int i=0;i<n;i++)Sweep(dt/n,step/(period*n),travel/n,yaw/n);
        // Blend actor-space pivots, then solve back into the actual parent space.
        // Blending local rotations in a long chain accumulates a large rigid-body
        // swing at its end and can leave all rear contacts suspended on a turn.
        float power=Ease(load);
        if(power<.00001f&&!longBody){Contact(dst,parent);return;}
        var up=Quaternion.Identity;
        var prior=Vector3.Zero;
        for(int j=parent[joint];j>=0;j=parent[j]){
            prior=Vector3.Transform(prior*dst[j].S,dst[j].Q)+dst[j].P;
            up=Quaternion.Normalize(dst[j].Q*up);
        }
        Span<Vector3> target=stackalloc Vector3[chain.Length];
        Span<Quaternion> rotation=stackalloc Quaternion[chain.Length];
        Span<float> reach=stackalloc float[chain.Length];
        var wave=new Vector2(MathF.Cos(arc*2*MathF.PI),MathF.Sin(arc*2*MathF.PI));
        var origin=prior;
        var orientation=up;
        for(int i=0;i<chain.Length;i++){
            ref readonly var link=ref chain[i];
            ref readonly var point=ref dst[joint+i];
            origin+=Vector3.Transform(point.P,orientation);
            orientation=Quaternion.Normalize(orientation*point.Q);
            rotation[i]=orientation;
            reach[i]=point.P.Length();
            float m=Profile(i);
            float u=Ease((i-(longBody?7:1))*(longBody?.22f:1f));
            var rest=Twist(link.Point,lag[i]*(.13f+.87f*u));
            float gather=longBody?(.23f+.77f*u):.37f;
            var tail=new Vector3(gather*Vector2.Dot(wave,link.Wave),pulse[i]*Height(i),0);
            var resting=link.Point+m*(rest-link.Point+tail+slide[i]*(1-.41f*u));
            float weight=longBody?Ease(i*.27f):1;
            target[i]=Vector3.Lerp(origin,resting,power*weight);
        }
        if(longBody){
            Transport(dst,target,prior,up,dt,power);
            Contact(dst,parent);
            return;
        }
        // Constrain extension both ways. Preserve the original chest end.
        for(int iter=0;iter<10;iter++){
            for(int j=1;j<chain.Length;j++){
                int b=iter%2==1?j:chain.Length-j,a=b-1;
                float original=reach[b],relax=longBody?.086f:.178f;
                var delta=target[b]-target[a];
                float current=Math.Max(.0001f,delta.Length());
                var correct=delta*(1-Math.Clamp(current,original*(1-relax),original*(1+relax))/current);
                float mix=longBody?(a==0?0:a==1?.21f:.5f):.48f;
                target[a]+=mix*correct;target[b]-=(1-mix)*correct;
            }
        }
        for(int i=0;i<chain.Length;i++){
            int j=joint+i;
            var native=dst[j];
            int a=i==chain.Length-1?i-1:i;
            var from=chain[a+1].Point-chain[a].Point;
            var toward=target[a+1]-target[a];
            float flex=longBody?Ease(i*.26f):1;
            var swing=Aim(from,toward);
            var fit=Quaternion.Slerp(Quaternion.Identity,swing,longBody?(.64f+.31f*Ease((i-6)*.3f)):.46f)*chain[i].Aim;
            var rot=Quaternion.Normalize(Quaternion.Slerp(rotation[i],fit,power*flex));
            var inv=Quaternion.Conjugate(Quaternion.Normalize(up));
            Vector3 p=Vector3.Transform(target[i]-prior,inv);
            if(i==0&&!longBody&&reach[0]>.0001f&&p.LengthSquared()>.0001f)
                p=Vector3.Normalize(p)*Math.Clamp(p.Length(),reach[0]*.83f,reach[0]*1.17f);
            dst[j]=new Pose(p,Quaternion.Normalize(inv*rot),native.S);
            prior+=Vector3.Transform(p,up);
            up=rot;
        }
        Contact(dst,parent);
    }
    // Weighted underside vertices measured on the supplied mesh. The same
    // coordinates work on a lunge and a seated twist of the tail. Shift only
    // the coil, keeping the point of the weapon on the original action.
    readonly record struct Pad(int At,Vector4 Point,bool End);
    static Pad[] Read(string s,int joints){
        using var stream=new System.IO.MemoryStream(Convert.FromBase64String(s),false);
        using var r=new System.IO.BinaryReader(stream);
        var pts=new System.Collections.Generic.List<Pad>();
        int n=r.ReadUInt16();
        if(n<1||n>1500)throw new System.IO.InvalidDataException("tail budget");
        for(int j=0;j<n;j++){
            int l=r.ReadByte();
            if(l<1||l>4)throw new System.IO.InvalidDataException("tail weights");
            for(int b=0;b<l;b++){
                int i=r.ReadUInt16();
                var p=new Vector4(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                if(i>=joints||!(p.LengthSquared()<400f))throw new System.IO.InvalidDataException("tail support");
                pts.Add(new Pad(i,p,b+1==l));
            }
        }
        if(stream.Position!=stream.Length)throw new System.IO.InvalidDataException("tail size");
        return pts.ToArray();
    }
    float Hold(int i)=>i<0||i>=chain.Length?0:longBody?Ease(i*.267f):1;
    void Contact(Pose[] pose,int[] parent){
        Span<Vector4> y=stackalloc Vector4[pose.Length];
        for(int i=0;i<pose.Length;i++){
            var b=parent[i]<0?new Vector4(0,1,0,0):y[parent[i]];
            var h=new Vector3(b.X,b.Y,b.Z);
            ref readonly var p=ref pose[i];
            y[i]=new Vector4(Vector3.Transform(h,Quaternion.Conjugate(p.Q))*p.S,b.W+Vector3.Dot(h,p.P));
        }
        float sum=0,weight=0,amount=-5;
        foreach(ref readonly var pin in (longBody?PearlPads:GallPads).AsSpan()){
            sum+=Vector4.Dot(y[pin.At],pin.Point);
            weight+=pin.Point.W*Hold(pin.At-joint);
            if(!pin.End)continue;
            if(weight>.17f)amount=MathF.Max(amount,(.0052f-sum)/weight);
            sum=weight=0;
        }
        amount=Math.Clamp(amount,longBody?-.24f:-.09f,longBody?.33f:.14f);
        if(longBody){RollContact(pose,y,amount);return;}
        float start=0;
        for(int i=0;i<chain.Length;i++){
            int j=i+joint;
            var axial=y[parent[j]];
            float h=Hold(i);
            ref var pose0=ref pose[j];
            var p=pose0.P+(amount*(h-start))*new Vector3(axial.X,axial.Y,axial.Z);
            pose0=new Pose(p,pose0.Q,pose0.S);start=h;
        }
    }
}
