// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.Chaos;

// The curvature of the supplied Canoptek Wraith in the actual silhouette of
// this 127-joint skin. Every joint stays in its parent frame. No root motion
// is sent back to the game. Position and heading come from the local actor.
internal sealed partial class Serpent {
    const int Dorsal=31,Count=48,Sole=Dorsal+Count,End=Sole+Count,Width=Count+4;
    const float Beat=1.32801f,Radius=4.00203f,Grip=.38455f,Pitch=.05851f;
    const float MaxSlide=.61385f,MaxTurn=.14004f,Recovery=.02916f,Raise=.14495f;
    const float Length=6.85f,Spine=.965f,Roll=1.18f;
    readonly record struct Datum(Vector3 P,float Yaw);
    readonly record struct Source(int A,int B,float Weight){
        internal Vector3 Read(int offset)=>Vector3.Lerp(Song.Values[A+offset],Song.Values[B+offset],Weight);
    }
    static Source Frame(float phase){
        float value=Wrap(phase)*Samples;
        int first=Math.Min(Samples-1,(int)value);
        return new Source(first*Width,((first+1)%Samples)*Width,value-first);
    }
    static class Song {
        internal static readonly Vector3[] Values=Decode();
        static Vector3[] Decode(){
            byte[] data=Convert.FromBase64String(Ring);
            int length=Width*Samples;
            if(!BitConverter.IsLittleEndian||data.Length!=length*12)throw new InvalidOperationException("serpent samples");
            var table=new Vector3[length];
            System.Runtime.InteropServices.MemoryMarshal.Cast<byte,Vector3>(data.AsSpan()).CopyTo(table);
            foreach(var a in table)if(!(a.LengthSquared()<24))throw new InvalidOperationException("serpent extent");
            return table;
        }
    }
    readonly Datum[] contact=new Datum[Count],curve=new Datum[Count];
    readonly Vector3[] velocity=new Vector3[Count];
    readonly float[] yawRate=new float[Count],lift=new float[Count],trail=new float[Count];
    readonly Pose[] bind;
    float returnMix,phase,arc,load,follow,lean,reach,bank,drive,still,wind,unfold,gather;
    Vector3 upper,counter;
    Datum root;
    internal static Serpent Match(Recipe d,Library lib,int seed)=>
        d.Key=="lw_fulgrim"&&d.Bones==End&&lib.Parent.Length==End?new Serpent(lib,seed):null;
    Serpent(Library lib,int seed){
        bind=lib.Tracks[0].Data;
        arc=phase=((uint)seed*49157u & 65535)/65536f;
        Reset();
    }
    internal void Reset(){
        load=lean=reach=bank=drive=still=follow=wind=0;
        upper=counter=Vector3.Zero;
        leftWing=rightWing=default;
        root=default;unfold=gather=returnMix=stretch=turnBehind=extensionRate=0;
        for(int i=0;i<Count;i++){
            contact[i]=curve[i]=new Datum(bind[Sole+i].P,0);
            yawRate[i]=trail[i]=lift[i]=0;
            velocity[i]=Vector3.Zero;
        }
    }
    static float Sat(float x)=>Math.Clamp(x,0,1);
    static float Smooth(float t){t=Sat(t);return t*t*(3-2*t);}
    static float Push(float t){t=Sat(t);return t*t*t*(10+t*(-15+6*t));}
    static float Dampen(float dt,float time)=>1-MathF.Exp(-dt/time);
    static float Wrap(float p)=>p-MathF.Floor(p);
    static Vector3 Spin(Vector3 v,float yaw){
        float s=MathF.Sin(yaw),c=MathF.Cos(yaw);
        return new Vector3(v.X*c+v.Z*s,v.Y,v.Z*c-v.X*s);
    }
    static Vector3 Limit(Vector3 offset,float limit){
        float d=offset.LengthSquared();
        return d>limit*limit?offset*(limit/MathF.Sqrt(d)):offset;
    }
    static Quaternion Turn(float v)=>Quaternion.CreateFromAxisAngle(Vector3.UnitY,v);
    static Vector3 Flat(Vector3 v)=>new(v.X,0,v.Y);
    // Integrate the retargeted tangent through the spine. No new length is
    // introduced while the two S bends open. The loose tail and the stance
    // are independent so that the travelling pressure wave can grip the floor.
    readonly float[] flex=new float[Count];
    readonly Vector3[] extended=new Vector3[Count];
    readonly Datum[] shoes=new Datum[Count];
    float stretch,extensionRate,turnBehind;
    void Path(Source wave,float dt,float openness,float turnRate,float haste,float effort,float free){
        // On a short pivot, keep room between the returning hook and the
        // forward shoulders. The inside bend opens before it accepts yaw.
        float pivotRoom=Smooth(MathF.Abs(bank)*1.45f)*.301f;
        float desired=MathF.Max(pivotRoom,openness*(1-.083f*MathF.Abs(bank)));
        float lag=1-MathF.Exp(-dt/.16f);
        float openingRate=Sat(.226f+.103f*MathF.Max(0,haste));
        float pull=Math.Clamp((desired-stretch)*2.63f,-.49f,openingRate);
        extensionRate+=(pull-extensionRate)*lag;
        stretch=Sat(stretch+extensionRate*dt);
        turnBehind+=(Math.Clamp(-turnRate*.385f,-.49f,.49f)-turnBehind)*Dampen(dt,.31f);
        var p=bind[Sole].P;
        var pivot=bind[3].P;
        extended[0]=root.P+pivot+Spin(p-pivot,root.Yaw);
        float mixed=effort*(.61f+.39f*free);
        for(int i=1;i<Count;i++){
            var source=wave.Read(i+1);
            float f=(float)i/(Count-1);
            float pullback=Math.Clamp(-turnRate*(.06f+.51f*f*f),-.74f,.74f);
            trail[i]+=(pullback-trail[i])*Dampen(dt,.105f+.415f*f*f);
            float bias=Smooth((f-.025f)/.625f);
            float steering=(.67f*trail[i]+.33f*turnBehind)*bias*(.082f+.82f*stretch);
            float motion=source.X+stretch*(source.Y-source.X);
            float orient=source.Z*stretch+motion*mixed+steering;
            orient=root.Yaw+(orient-root.Yaw)*Smooth(i/6f);
            flex[i]=orient;
            var pole=bind[Sole+i].P;
            extended[i]=extended[i-1]+Spin(pole-p,orient);
            p=pole;
        }
        flex[0]=root.Yaw;
    }
    void Sweep(float dt,float advance,Vector3 delta,float radians,float action){
        float speed=advance*Beat/dt;
        float active=Smooth((speed-.013f)/.44f);
        float fade=Dampen(dt,.080f);
        load+=(active-load)*Dampen(dt,active>load?.162f:.143f);
        float effort=Smooth(load);
        float free=1-Smooth((action-.006f)/.954f);
        float bend=effort*free;
        float rate=Math.Clamp(speed/(Length+.78f*stretch),.0f,.578f);
        still=Wrap(still+dt*.217f);
        arc=Wrap(arc+dt*rate);
        var wave=Frame(arc);
        var raw=wave.Read(0)*bend*Spine;
        root=new Datum(Flat(raw),raw.Z);
        var baseShift=Spin(delta,-.5f*radians);
        float turnRate=radians/dt;
        float side=delta.X/dt;
        float haste=delta.Z/dt;
        bank+=(Math.Clamp(.65f*turnRate+.12f*side,-1,1)-bank)*Dampen(dt,.184f);
        drive+=(Math.Clamp(haste*.31f,-.76f,1)-drive)*Dampen(dt,.219f);
        lean+=(free*effort-lean)*Dampen(dt,.191f);
        reach+=(drive-reach)*Dampen(dt,.325f);
        float forward=Smooth(Math.Clamp(drive*1.5f,0,1));
        float rise=Effort(forward,dt);
        gather+=(rise-gather)*Dampen(dt,.207f);
        Path(wave,dt,gather,turnRate,haste,effort,free);
        float moving=MathF.Abs(extensionRate);
        float working=MathF.Max(active,Smooth(moving*7));
        float loose=(1-working)*Dampen(dt,.119f);
        advance=MathF.Max(advance,dt*moving*2.43f);
        phase=Wrap(phase+advance);
        float gain=advance>.00001f?working/advance:0;
        upper=wave.Read(Count+2);
        counter=wave.Read(Count+3);
        for(int i=0;i<Count;i++){
            // The planted surface and dorsal plates share the same lateral
            // bend. Drive the anchor with measured world travel plus the
            // station's own motion. Recover the lost distance only in the air.
            var aim=extended[i];
            var prior=curve[i];
            float yaw=(i+1<Count)?.5f*(flex[i]+flex[i+1]):flex[i];
            var distance=aim-Spin(prior.P,-radians)+baseShift;
            velocity[i]=Vector3.Lerp(velocity[i],Limit(distance*gain,2.18f),fade);
            yawRate[i]+=(Math.Clamp((yaw-prior.Yaw+radians)*gain,-.49f,.49f)-yawRate[i])*fade;
            curve[i]=new Datum(aim,yaw);
            float u=Wrap(phase-i*Pitch);
            float t=Sat((u-Grip)/(1-Grip));
            float shift=.5f*Grip-u+Push(t);
            float arch=4*t*(1-t);arch*=arch;
            lift[i]=Raise*arch*MathF.Max(effort,working*Smooth(moving*5));
            var held=contact[i];
            float blend=Dampen(advance*arch,Recovery);
            var here=Spin(held.P,-radians)-baseShift;
            var step=Vector3.Lerp(here-aim,velocity[i]*shift,blend);
            float theta=(held.Yaw-radians-yaw)*(1-blend)+shift*yawRate[i]*blend;
            contact[i]=new Datum(aim+Limit(step*(1-loose),MaxSlide),yaw+Math.Clamp(theta*(1-loose),-MaxTurn,MaxTurn));
        }
        for(int i=0;i<Count;i++){
            int a=i==0?0:i-1,b=i==Count-1?i:i+1;
            var h=contact[i];
            float w=.295f*Smooth((lift[i]-.005f)/.065f);
            // Let adjacent lifted plates share effort without sliding a
            // planted surface. Keep the rest curvature under this filter.
            var d=(contact[a].P-curve[a].P)+(contact[b].P-curve[b].P)-2*(h.P-curve[i].P);
            float da=(contact[a].Yaw-curve[a].Yaw)+(contact[b].Yaw-curve[b].Yaw)-2*(h.Yaw-curve[i].Yaw);
            shoes[i]=new Datum(h.P+d*w,h.Yaw+da*w);
        }
        follow+=(trail[Count-1]-follow)*Dampen(dt,.172f);
        float terminal=bend*(wave.Read(Count+1).Z+.106f*counter.X);
        wind+=(terminal-wind)*Dampen(dt,.115f);
    }
    float Effort(float goal,float dt){
        // Travel begins and ends on two different curves. The head leads the
        // change of posture. A mid-stride stop can smoothly reverse either one.
        float d=goal-unfold;
        returnMix+=((d>0?1f:0f)-returnMix)*Dampen(dt,.110f);
        float rate=2.85f*dt;
        unfold+=Math.Clamp(d,-rate,rate);

        float u=Sat(unfold)*10;
        int n=Math.Min(9,(int)u);
        float start=Begin[n]+(Begin[n+1]-Begin[n])*(u-n);
        float end=EndMove[n]+(EndMove[n+1]-EndMove[n])*(u-n);
        return end+(start-end)*returnMix;
    }
    static void Angle(Pose[] data,int i,float pitch,float yaw,float roll){
        var q=data[i];
        var d=Quaternion.CreateFromYawPitchRoll(yaw,pitch,roll);
        data[i]=new Pose(q.P,Quaternion.Normalize(d*q.Q),q.S);
    }
    void Torso(Pose[] data,float free){
        // Pitch enters from the lower ribcage. The collar leads, the eyes
        // counter-rotate, and plate, hand and blade inherit the same transform.
        // At full action, only the weapon author's original attack is applied.
        float a=lean*free*Roll;
        float wave=MathF.Sin(still*6.2831853f)*free*(1-lean);
        float tip=upper.X;
        float hips=.057f*drive+.038f*(drive-reach)+.058f*gather;
        float steering=.171f*bank;
        float roll=a*(-.093f*tip-.095f*bank);
        float yaw=a*(steering+.112f*counter.Y);
        float pitch=a*(hips+.046f+.042f*upper.Y);
        Angle(data,3,.61f*pitch+.011f*wave,.34f*yaw,.63f*roll+.017f*wave);
        Angle(data,4,.56f*pitch+.018f*a*upper.Z,.76f*yaw,.50f*roll-.013f*wave);
        Angle(data,5,-pitch*.58f,-.32f*yaw+.036f*a*counter.X,-.60f*roll);
        for(int j=0;j<2;j++){
            float side=1-j*2;
            float catchUp=a*(counter.Z+.29f*side*tip);
            Angle(data,6+2*j,-a*.099f+.031f*catchUp,side*(.132f*a+.086f*catchUp),-.29f*roll+side*(.075f*catchUp+.018f*wave));
            Angle(data,7+2*j,-.058f*a+.089f*catchUp,side*(.081f*a+.093f*catchUp),side*.151f*catchUp);
            Angle(data,27+2*j,-.113f*a+.054f*catchUp,-.24f*yaw,-.66f*roll);
            Angle(data,28+2*j,-.18f*a+.097f*catchUp,.041f*catchUp,-.88f*roll);
        }
    }
    internal void Apply(Pose[] data,float dt,float metres,float yaw,float strafe,float action){
        var delta=new Vector3(strafe,0,metres);
        float length=delta.Length()+MathF.Abs(yaw)*Radius;
        if(!float.IsFinite(length)||length>dt*57+.15f){Reset();return;}
        int n=Math.Clamp((int)MathF.Ceiling(MathF.Max(dt*60,length/.079f)),1,34);
        for(int i=0;i<n;i++)Sweep(dt/n,length/(Beat*n),delta/n,yaw/n,action);
        var joint=data[0];
        var hinge=bind[3].P;
        var shift=root.P+hinge-Spin(hinge,root.Yaw);
        var hub=Turn(root.Yaw);
        data[0]=new Pose(joint.P+Vector3.Transform(shift,joint.Q),Quaternion.Normalize(joint.Q*hub),joint.S);
        var inv=Quaternion.Conjugate(hub);
        var p=data[1];
        var q=data[2];
        Vector3 end=default;
        float terminal=0;
        for(int i=0;i<Count;i++){
            float s=i/(float)(Count-1);
            var low=shoes[i];
            var hi=curve[i];
            var l=bind[Sole+i];
            var h=bind[Dorsal+i];
            data[Sole+i]=new Pose(Vector3.Transform(low.P-shift,inv)+Vector3.UnitY*lift[i],Turn(low.Yaw-root.Yaw),l.S);
            float compliance=.145f*(1-Smooth((s-.8f)/.20f));
            float twist=hi.Yaw+(low.Yaw-hi.Yaw)*compliance;
            var crown=Vector3.Lerp(hi.P,low.P,compliance)+Vector3.UnitY*(h.P.Y+.27f*lift[i]);
            data[Dorsal+i]=new Pose(Vector3.Transform(crown-shift,inv),Turn(twist-root.Yaw),h.S);
            if(i==Count-1){end=crown;terminal=twist;}
        }
        var parent=bind[Dorsal+Count-1].P;
        var tail=end+Spin(p.P-parent,terminal);
        var first=Quaternion.Normalize(Turn(terminal-root.Yaw)*p.Q);
        data[1]=new Pose(Vector3.Transform(tail-shift,inv),first,p.S);
        float free=1-Smooth((action-.006f)/.954f);
        float sway=.36f*follow-.14f*terminal+wind*1.17f;
        data[2]=new Pose(q.P,Quaternion.Normalize(Turn(sway+.07f*gather)*q.Q),q.S);
        Torso(data,free);
        Brace(data,action);
        TrailWings(data,dt,action);
    }
}
