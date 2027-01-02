// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
using V=System.Numerics.Vector3;
using Q=System.Numerics.Quaternion;
using static System.MathF;
namespace Demeisen.Chaos;

// Corrections are local joint rotations only. Never move the host or edit a track.
internal sealed partial class GroundStep {
    readonly struct Frame {
        internal readonly V pos;
        internal readonly Q q;
        internal Frame(V p,Q r){pos=p;q=r;}
        internal Frame Child(Pose p)=>new(pos+V.Transform(p.P,q),Q.Normalize(q*p.Q));
    }
    readonly Leg[] legs;
    GroundStep(Library lib, params Leg[] limbs){
        legs=limbs;
        foreach(var leg in legs)leg.Bind(lib.Parent);
    }
    internal void Reset(){foreach(var leg in legs)leg.Reset();}
    internal void Apply(Pose[] p,float dt,float forward,float yaw,float side,float travel,float attack){
        if(!float.IsFinite(forward+side+yaw)||Abs(yaw)>1.14f||Abs(forward)+Abs(side)>68*dt){
            Reset();return;
        }
        // The host deltas are in the basis halfway between headings.
        Q turn=Q.CreateFromAxisAngle(V.UnitY,-yaw);
        V delta=V.Transform(new V(side,0,forward),Q.CreateFromAxisAngle(V.UnitY,-yaw*.5f));
        int supports=0;
        foreach(var leg in legs)if(leg.Measure(p))supports++;
        foreach(var leg in legs)leg.Solve(p,dt,turn,delta,travel,attack,ref supports);
    }

    sealed class Leg {
        readonly int hip,knee,foot;
        readonly V pad;
        int[] chain;
        bool ready;
        V anchor,correction;
        float release,lift;
        Frame parent,h,k,a;
        V sole,thigh,shin;
        float u,v,reach,height;
        bool down,valid;
        readonly bool heavy;
        internal Leg(int h,int k,int f,V s,bool stable=false){
            hip=h;knee=k;foot=f;pad=s;heavy=stable;
        }
        internal void Bind(int[] parents){
            if(parents[foot]!=knee||parents[knee]!=hip)return;
            int count=0;
            for(int j=parents[hip];j>=0;j=parents[j])count++;
            chain=new int[count];
            for(int j=parents[hip];j>=0;j=parents[j])chain[--count]=j;
        }
        internal void Reset(){ready=false;release=lift=0f;correction=V.Zero;}
        static float EaseHeel(float t)=>t+t*t*(1-t);
        static Q Arc(V a,V b){
            float w=a.Length()*b.Length()+V.Dot(a,b);
            return w<1e-7f?Q.Identity:Q.Normalize(new Q(V.Cross(a,b),w));
        }
        static void Set(ref Pose p,Q parent,Q world){
            p=new Pose(p.P,Q.Normalize(Q.Conjugate(parent)*world),p.S);
        }
        internal bool Measure(Pose[] p){
            valid=false;
            if(chain==null)return false;
            parent=new(V.Zero,Q.Identity);
            foreach(int j in chain){
                if(V.DistanceSquared(p[j].S,V.One)>.00001f){Reset();return false;}
                parent=parent.Child(p[j]);
            }
            h=parent.Child(p[hip]);k=h.Child(p[knee]);a=k.Child(p[foot]);
            sole=a.pos+V.Transform(pad,a.q);
            thigh=k.pos-h.pos;shin=a.pos-k.pos;
            u=thigh.Length();v=shin.Length();reach=u+v;
            if(Min(u,v)<.12f||!float.IsFinite(reach)){Reset();return false;}
            height=Math.Clamp(reach*.063f,.065f,.15f);
            valid=true;
            down=sole.Y<height;
            return down&&release<=0f;
        }
        internal void Solve(Pose[] p,float dt,Q turn,V delta,float travel,float attack,ref int supports){
            if(!valid)return;
            // The original clip supplies the takeoff step. Plant on the
            // first fully mixed step, then release into the authored stop.
            if(heavy&&travel<.999f){
                if(ready){ready=false;release=1f;}
                if(release<=0f){Reset();return;}
            }
            // Hold a continuous support patch through both blends. Release
            // on lift, at full attack, or when a stationary leg needs a step.
            if(!ready&&release<=0f){
                anchor=sole;
                ready=down&&attack<.8f;
                return;
            }
            V shift;
            if(ready){
                shift=V.Transform(anchor,turn)-delta-sole;
                shift.Y=0;
                if((travel<=0f&&correction.Length()<.001f)||attack>=.8f){Reset();return;}
                bool reset=travel<=0f||shift.Length()>.205f*reach;
                // Let a lifting toe leave the contact phase before the knee unfolds.
                bool stepping=heavy&&(sole.Y>height*.78f||
                    (shift-V.Transform(correction,turn)).Length()>Max(2.3f*dt,delta.Length()*1.34f));
                if(stepping||sole.Y>height*1.25f||reset&&(supports>1||shift.Length()>.315f*reach||!down)){
                    lift=0f;
                    if(down&&supports>1&&correction.Length()>.028f*reach){
                        --supports;
                        lift=heavy?0f:Min(.14f,.077f*reach);
                    }
                    ready=false;release=1f;
                }
            }else shift=V.Zero;
            if(release>0f){
                release=Max(0,release-dt/(heavy?.248f:.19f));
                correction=V.Transform(correction,turn);
                shift=correction*(release*release*(3-2*release));
                shift.Y=lift*Sin(PI*release);
            }
            if(shift.LengthSquared()<1e-9f){anchor=sole;correction=V.Zero;return;}
            // Preserve the vertical reach. A horizontally unreachable lock
            // must yield rather than pulling the planted foot into the air.
            if(heavy){
                // Ease off before the authored attack fully owns the pose.
                float weight=Math.Clamp((.8f-attack)*2.5f,0f,1f);
                V rest=thigh+shin;
                float stand=rest.Length();
                float amount=shift.Length();
                if(amount>1e-6f){
                    // Yield while there is still knee bend left. Solve on the
                    // direction of the request so the heel stays at the same Y.
                    V along=shift/amount;
                    float tilt=V.Dot(rest,along);
                    float budget=.70f*Max(0f,(reach-stand)*(reach+stand));
                    float cap=Min(reach*.103f,Sqrt(tilt*tilt+budget)-tilt);
                    if(cap<=1e-5f)shift=V.Zero;
                    else{
                        float f=Min(1f,amount/cap);
                        float eased=f<=.60f?f:.6f+.4f*EaseHeel((f-.6f)*2.5f);
                        shift=along*(eased*cap*weight*weight*(3-2*weight));
                    }
                }
            }
            V aim=thigh+shin+shift;
            float limit=Max((thigh+shin).Length(),reach*.992f);
            float radius=Max(0,limit*limit-aim.Y*aim.Y);
            float horizontal=aim.X*aim.X+aim.Z*aim.Z;
            if(horizontal>radius){
                float scale=Sqrt(radius/horizontal);
                aim.X*=scale;aim.Z*=scale;
            }
            float span=aim.Length();
            if(span<.001f){Reset();return;}
            V axis=aim/span;
            float d=Math.Clamp(span,Abs(u-v)+.0001f,limit);
            float x=(u*u-v*v+d*d)/(2*d);
            V pole=V.Transform(thigh,Arc(thigh+shin,axis));
            pole-=axis*V.Dot(axis,pole);
            if(pole.LengthSquared()<1e-8f){Reset();return;}
            V upper=x*axis+Sqrt(Max(0,u*u-x*x))*V.Normalize(pole);
            Q h2=Q.Normalize(Arc(thigh,upper)*h.q);
            Q k2=Q.Normalize(Arc(shin,d*axis-upper)*k.q);
            Set(ref p[hip],parent.q,h2);
            Set(ref p[knee],h2,k2);
            Set(ref p[foot],k2,a.q);
            if(ready){
                correction=d*axis-(thigh+shin);
                anchor=sole+correction;
            }
        }
    }
}
