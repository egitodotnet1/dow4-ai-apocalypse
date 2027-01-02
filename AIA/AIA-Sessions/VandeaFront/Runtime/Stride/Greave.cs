// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Visual lower limb adjustment only. All transforms local to the original upright rig.
using System;
using System.Numerics;
using System.Runtime.InteropServices;
using static System.MathF;
namespace NorthVandea;
using V=Vector3;
using Q=Quaternion;
[StructLayout(LayoutKind.Sequential)]
internal readonly struct TreadPin {
    internal readonly V Local,Delta;
    internal V At(float slide)=>Local+Delta*slide;
}
[StructLayout(LayoutKind.Sequential)]
internal struct ShoePose {
    internal V Offset;
    internal Q Rotation;
    internal V Scale;
    internal V At(V pivot)=>Offset+V.Transform(pivot*Scale,Rotation);
    internal void Rotate(Q roll,V origin,V destination){
        Offset=destination+V.Transform(Offset-origin,roll);
        Rotation=Q.Normalize(roll*Rotation);
    }
    internal readonly bool Valid=>Abs(Rotation.LengthSquared()-1)<.005f&&Offset.LengthSquared()<140000&&
                   Scale.LengthSquared()<70&&Scale.X>.01f&&Scale.Y>.01f&&Scale.Z>.01f;
}

internal readonly struct Leg {
    internal readonly int H,K,A,Case,Count;
    internal readonly V Hip,Knee,Ankle;
    internal readonly bool Tall;
    internal Leg(int h,int k,int a,int shield,int n,V hip,V knee,V ankle){
        H=h;K=k;A=a;Case=shield;Count=n;Hip=hip;Knee=knee;Ankle=ankle;Tall=n==1;
    }
    // Player movement pivots and the original Movario bind joints. No transfer from Titania.
    internal static readonly Leg[] Small={
        new(150,162,191,164,11,new(-4.043456f,14.634906f,-.094800f),new(-5.069570f,9.292950f,1.359209f),new(-6.551182f,1.114508f,-.215262f)),
        new(167,177,202,179,11,new(4.012480f,14.632377f,-.098395f),new(5.052626f,9.357100f,1.572660f),new(6.561500f,1.226010f,-.215262f))};
    internal static readonly Leg[] TallPair={
        new(2,3,4,11,1,new(-10.693f,55.5f,-.45f),new(-11.8252f,31.65f,.075f),new(-12.58f,6.75f,.3f)),
        new(5,6,7,12,1,new(10.693f,55.5f,-.45f),new(11.8252f,31.65f,.075f),new(12.58f,6.75f,.3f))};
    internal static readonly int[] LargeJoints={2,3,4,5,6,7,11,12,28,29};
    internal static readonly int[] SmallJoints=Lower();
    static int[] Lower(){
        var result=new int[15+13+22];int at=0;
        for(int k=150;k<=164;k++)result[at++]=k;
        for(int k=167;k<=179;k++)result[at++]=k;
        for(int k=191;k<=212;k++)result[at++]=k;
        return result;
    }
}

internal readonly record struct Landing(float Rise,float Residual,float Grade,float Knee,float Adjustment,bool Applied);
internal static class Greave {
    static Q FromTo(V a,V b){
        float length=Sqrt(a.LengthSquared()*b.LengthSquared());
        float d=length+V.Dot(a,b);
        if(!(d>.000001f))return Q.Identity;
        return Q.Normalize(new Q(V.Cross(a,b),d));
    }
    static float Gain(float t){ t=Math.Clamp(t,0f,1f);return t*t*(3-2*t); }
    static void Rotate(Span<ShoePose> body,int first,int end,Q turn,V from,V to){
        for(int k=first;k<end;k++)body[k].Rotate(turn,from,to);
    }
    // Fit the low envelope after rotation about the ankle. The authored swing and
    // foot roll stay in the animation. A lifting foot does not stick to the floor.
    static float Lift(in Footing floor,Span<ShoePose> body,in Leg leg,V ankle,Q roll,float slide){
        float flat=float.PositiveInfinity,tilted=float.PositiveInfinity;
        for(int j=leg.A;j<leg.A+leg.Count;j++){
            var pose=body[j];
            foreach(ref readonly var pin in LowerEdge.Vertices[j].AsSpan()){
                V local=pose.At(pin.At(slide));
                V moved=ankle+V.Transform(local-ankle,roll);
                flat=Min(flat,local.Y);
                tilted=Min(tilted,moved.Y-floor.Floor(moved));
            }
        }
        return flat-tilted;
    }
    static float Cuff(Span<ShoePose> body,int index,in Footing floor){
        ref var guard=ref body[index];
        float gap=float.PositiveInfinity;
        foreach(ref readonly var pin in LowerEdge.Vertices[index].AsSpan()){
            V at=guard.At(pin.Local);
            gap=Min(gap,at.Y-floor.Floor(at));
        }
        return Math.Clamp(-gap+.014f,0,.95f);
    }
    internal static Landing Fit(in Footing floor,Span<ShoePose> body,in Leg leg,float slide){
        V hip=body[leg.H].At(leg.Hip),knee=body[leg.K].At(leg.Knee),ankle=body[leg.A].At(leg.Ankle);
        if(!float.IsFinite(hip.Y+knee.Y+ankle.Y+floor.Zero+slide)||slide<0||slide>1.001f)return default;
        // Respect the low firing brace. No second authority on a kneeling or falling machine.
        if(knee.Y<(leg.Tall?12:4)||hip.Y<=knee.Y||knee.Y<=ankle.Y)return default;
        float slope=floor.Normal(ankle,leg.Tall?9.5f:3.6f,out V normal,out float curve);
        if(!(slope<.32f&&curve*floor.Scale<2.5f))return default;
        Q roll=FromTo(V.UnitY,normal);
        float lift=Lift(floor,body,leg,ankle,roll,slide);
        if(!(Abs(lift)*floor.Scale<(leg.Tall?6f:3.4f))||Abs(lift)+slope<.00008f)return default;
        // Blend at the limits instead of snapping either joint at a cliff or a kneel.
        float strength=Gain((.32f-slope)/.12f)*Gain((2.5f-curve*floor.Scale)/1.1f)
            *Gain(((leg.Tall?6f:3.4f)-Abs(lift)*floor.Scale)/(leg.Tall?2f:1.2f))
            *Gain((knee.Y-(leg.Tall?12f:4f))/(leg.Tall?8f:1.75f))
            *Gain((hip.Y-knee.Y)/(leg.Tall?6f:2f))*Gain((knee.Y-ankle.Y)/(leg.Tall?6f:1.5f));
        if(!(strength>.00001f))return default;
        if(strength<1){
            roll=Q.Slerp(Q.Identity,roll,strength);
            lift*=strength;
        }
        V oldUpper=knee-hip,oldLower=ankle-knee;
        float l=oldUpper.Length(),r=oldLower.Length();
        V wish=ankle+V.UnitY*lift;
        V to=wish-hip;
        float desired=to.Length();
        if(!(desired>Abs(l-r)+.01f&&l>1&&r>1))return default;
        // Work in the plane orthogonal to the reach. A straight steel leg has
        // no reliable knee pole. Preserve the donor's bend across that instant.
        // The opposed pistons disappear into the hip, guards and ankle housings.
        // Never scale a bone or flip the knee to the other side at full reach.
        V direction=to/desired;
        V original=ankle-hip;
        float near=original.Length();
        if(!(near>1f))return default;
        V source=original/near;
        float baseX=V.Dot(oldUpper,source);
        V pole=V.Transform(oldUpper-source*baseX,FromTo(source,direction));
        float prop=baseX/near;
        float along=desired*prop;
        float baseT=pole.LengthSquared(),goalT=l*l-along*along;
        float damping=.102f*(l+r);
        float tension=(goalT-baseT)/(2f*(baseT+damping*damping));
        float bend=1f+tension/Sqrt(1f+2.1f*tension*tension);
        V mid=hip+direction*along+pole*bend;
        V final=wish;
        V d1=mid-hip,d2=wish-mid;
        Q top=FromTo(oldUpper,d1),low=FromTo(oldLower,d2);
        V run1=d1-V.Transform(oldUpper,top),run2=d2-V.Transform(oldLower,low);
        float stroke=.5f*Max(run1.Length(),run2.Length());
        V seat=hip+run1*.5f,shin=mid+run2*.5f;
        body[leg.H].Rotate(top,hip,seat);
        if(leg.Tall){
            body[leg.K].Rotate(low,knee,shin);
            body[leg.Case].Rotate(Q.Slerp(top,low,.5f),knee,mid);
            body[leg.H==2?28:29].Rotate(top,hip,seat);
        }else{
            Rotate(body,leg.H+1,leg.K,Q.Slerp(Q.Identity,top,.6f),hip,V.Lerp(hip,seat,.6f));
            Rotate(body,leg.K,leg.K+2,low,knee,shin);
            body[leg.K+2].Rotate(low,knee,mid);
        }
        Rotate(body,leg.A,leg.A+leg.Count,roll,ankle,final);
        float guard=0;
        if(!leg.Tall){
            guard=Cuff(body,leg.Case,floor)*strength;
            body[leg.Case].Offset.Y+=guard;
        }
        return new(lift,stroke,slope,(mid-knee).Length(),guard,true);
    }
}
