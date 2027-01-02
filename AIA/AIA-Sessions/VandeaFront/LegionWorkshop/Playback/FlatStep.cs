// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using static System.MathF;
using V=System.Numerics.Vector3;
using Q=System.Numerics.Quaternion;
namespace Demeisen.Chaos;

// Several exported rigs store hip, knee and ankle as siblings of the same node.
// Solve in that common space and write the two segment rotations and endpoints.
// Pad offsets are from the W07 skin and the Movement.csv traces via contacts.probe.
internal sealed class FlatStep {
    readonly Leg left,right;
    FlatStep(Leg a,Leg b){left=a;right=b;}
    internal static FlatStep Match(Recipe model, Library lib){
        if(lib.Parent.Length!=model.Bones || lib.Parent.Length<3 ||
           lib.Parent[0]!=-1 || lib.Parent[1]!=0 || lib.Tracks[1]==null)return null;
        FlatStep actor=model.Key switch {
            "raptor" when model.Bones==19 => new(new(13,15,17,new(-.005728f,-.007811f,.734340f)),new(14,16,18,new(-.086049f,.001142f,.733072f))),
            "plague" when model.Bones==49 => new(new(43,39,20,new(.047254f,.131602f,.129403f),18),new(44,40,21,new(.058352f,.130521f,.136305f),19)),
            "noise" when model.Bones==36 => new(new(32,26,8,new(.002108f,.139838f,.192549f)),new(33,27,9,new(-.002108f,.139838f,.192549f))),
            "obliterator" when model.Bones==21 => new(new(8,10,19,new(.022246f,.060037f,.330081f)),new(7,9,20,new(-.005559f,.033885f,.334322f))),
            // This boot rolls onto the tip. A centroid between toe and heel slides in both phases.
            "lord" when model.Bones==31 => new(new(12,14,16,new(.0001f,-.010f,.555f)),new(13,15,17,new(-.01f,.010f,.555f))),
            "magister" when model.Bones==29 => new(new(15,17,19,new(-.074978f,-.072507f,.292855f)),new(16,18,20,new(-.043234f,.051885f,.399633f))),
            _ => null
        };
        return actor!=null && actor.left.Valid(lib.Parent) && actor.right.Valid(lib.Parent)?actor:null;
    }
    internal void Reset(){left.Reset();right.Reset();}
    internal void Apply(Pose[] p,float dt,float forward,float yaw,float side,float travel,float attack){
        if(!(dt>0)||!float.IsFinite(dt+forward+yaw+side+travel+attack)||Abs(yaw)>1.14f||
           Abs(forward)+Abs(side)>68*dt||V.DistanceSquared(p[0].S,V.One)>.00001f||
           V.DistanceSquared(p[1].S,V.One)>.00001f){Reset();return;}
        Q parent=Q.Normalize(p[0].Q*p[1].Q);
        V origin=p[0].P+V.Transform(p[1].P,p[0].Q);
        Q turn=Q.CreateFromAxisAngle(V.UnitY,-yaw);
        V step=V.Transform(new V(side,0,forward),Q.CreateFromAxisAngle(V.UnitY,-yaw*.5f));
        left.Apply(p,origin,parent,turn,step,dt,travel,attack);
        right.Apply(p,origin,parent,turn,step,dt,travel,attack);
    }
    sealed class Leg {
        readonly int hip,knee,ankle,trim;
        readonly V pad;
        V anchor,offset,applied;
        bool planted;
        float release;
        internal Leg(int h,int k,int a,V sole,int detail=-1){
            hip=h;knee=k;ankle=a;pad=sole;trim=detail;
        }
        internal bool Valid(int[] p)=>p[hip]==1&&p[knee]==1&&p[ankle]==1&&(trim<0||p[trim]==1);
        internal void Reset(){planted=false;release=0;offset=applied=V.Zero;}
        static Q Arc(V a,V b){
            float w=a.Length()*b.Length()+V.Dot(a,b);
            return w<1e-7f?Q.Identity:Q.Normalize(new Q(V.Cross(a,b),w));
        }
        internal void Apply(Pose[] p,V origin,Q parent,Q turn,V step,float dt,float travel,float attack){
            Pose h=p[hip],k=p[knee],a=p[ankle];
            V upper=k.P-h.P,lower=a.P-k.P;
            float u=upper.Length(),v=lower.Length(),reach=u+v;
            if(!(u>.02f&&v>.02f)){Reset();return;}
            V sole=origin+V.Transform(a.P+V.Transform(pad*a.S,a.Q),parent);
            float threshold=Math.Clamp(.08f*reach,.065f,.13f);
            V shift=V.Zero;
            if(planted){
                anchor=V.Transform(anchor,turn)-step;
                shift=anchor-sole;
                shift.Y=0;
                if(travel<=0f||attack>=.8f||sole.Y>threshold*1.45f||shift.Length()>.32f*reach){
                    planted=false;
                    release=offset.Length()>.018f*reach?1f:0f;
                    shift=V.Zero;
                }
            }
            if(release>0){
                // A short unweighted replant returns to the authored pose.
                release=Max(0,release-dt/.16f);
                offset=V.Transform(offset,turn);
                shift=offset*(release*release*(3-2*release));
                if(sole.Y<threshold)shift.Y=Sin(PI*release)*.056f*reach;
            }else if(!planted){
                anchor=sole;
                planted=sole.Y<threshold&&attack<.8f;
            }
            // Bound the correction rate near full extension and through pole reversals.
            V previous=V.Transform(applied,turn);
            float weight=Math.Clamp(25f*(1f-(upper+lower).Length()/reach),.8f,1f);
            shift*=weight;
            float advance=V.Distance(previous,shift);
            if(advance>dt*3.3f*reach)
                shift=V.Lerp(previous,shift,dt*3.3f*reach/advance);
            applied=shift;
            if(shift.LengthSquared()<1e-10f){offset=V.Zero;return;}
            // Keep the requested sole height when the horizontal target is beyond reach.
            V span=V.Transform(a.P-h.P,parent)+shift;
            float xy=span.X*span.X+span.Z*span.Z;
            float limit=Max((upper+lower).Length(),reach*.991f);
            float max=Max(0,limit*limit-span.Y*span.Y);
            if(xy>max){
                float s=Sqrt(max/xy);
                span.X*=s;span.Z*=s;
            }
            V local=V.Transform(span,Q.Conjugate(parent));
            float d=local.Length();
            if(!(d>Abs(u-v)+.0001f)){Reset();return;}
            V axis=local/d;
            V pole=V.Transform(upper,Arc(upper+lower,local));
            pole-=axis*V.Dot(axis,pole);
            if(pole.LengthSquared()<1e-9f){Reset();return;}
            float x=(u*u+d*d-v*v)/(2*d);
            V target=x*axis+Sqrt(Max(0,u*u-x*x))*V.Normalize(pole);
            p[hip]=new Pose(h.P,Q.Normalize(Arc(upper,target)*h.Q),h.S);
            p[knee]=new Pose(h.P+target,Q.Normalize(Arc(lower,local-target)*k.Q),k.S);
            V move=h.P+local-a.P;
            p[ankle]=new Pose(a.P+move,a.Q,a.S);
            if(trim>=0)p[trim]=new Pose(p[trim].P+move,p[trim].Q,p[trim].S);
            if(planted){
                offset=V.Transform(move,parent);
                anchor=sole+offset;
            }
        }
    }
}
