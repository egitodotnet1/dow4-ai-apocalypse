// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.Chaos;

internal sealed partial class Bearing {
    static float Outside(ReadOnlySpan<Matrix4x4> world,ReadOnlySpan<Pin> surface){
        float x=float.PositiveInfinity,value=0;
        foreach(ref readonly var pin in surface){
            var a=world[pin.Bone];
            value+=Vector4.Dot(pin.Point,new Vector4(a.M11,a.M21,a.M31,a.M41));
            if(pin.Last){x=MathF.Min(x,value);value=0;}
        }
        return x;
    }
    float Train(ReadOnlySpan<Matrix4x4> world){
        // These are the two moving edges, measured after the fabric touches ground.
        float x=MathF.Min(Outside(world,segments[13].Points),Outside(world,segments[15].Points));
        return Math.Clamp(world[54].M41-x+.56f,1.33f,2.45f);
    }
    // Per live model. The shared contact table never holds the state of a tail or whip.
    internal sealed class Lash {
        const int Start=54,End=64;
        readonly Quaternion[] previous=new Quaternion[End-Start+1];
        bool ready;
        float outside;
        float drag;
        internal void SetPace(float dt,float locomotion){
            // Moving from the forward idle to a trailing cord is a large arc.
            // Follow at the handle. Give the last links time to unroll.
            float target=Math.Clamp(6.5f*locomotion,0,1);
            drag=dt<=0f||dt>.15f ? 0f : MathF.Max(target,drag-dt*1.52f);
        }
        Quaternion Tip(Quaternion from,Quaternion to,float dt,float delay){
            float c=MathF.Abs(Quaternion.Dot(from,to));
            if(c>.999999f)return to;
            float angle=2*MathF.Acos(Math.Clamp(c,0,1));
            float slow=drag*drag*(3-2*drag);
            float limit=dt/(angle*((1-slow)/(23f+delay*9)+slow/(3.50f+.72f*delay)));
            float tau=(1-slow)/(85-9*delay)+slow*(.054f+.122f*delay);
            float w=1-MathF.Exp(-dt/tau);
            return Quaternion.Normalize(Quaternion.Slerp(from,to,MathF.Min(w,limit)));
        }
        static float Radius(int joint)=>joint switch {
            60=>.20f,61=>.25f,62=>.235f,63=>.205f,64=>.177f,_=>.151f
        };
        static Quaternion Aim(Quaternion now,Vector3 delta,Vector3 fallback,float y){
            Vector3 offset=Vector3.Transform(delta,now);
            float length=offset.Length();
            if(offset.Y>=y||length<.001f)return now;
            Vector3 direction=new(offset.X,0,offset.Z);
            if(direction.LengthSquared()<1e-5f){
                direction=new(fallback.X,0,fallback.Z);
                if(direction.LengthSquared()<1e-5f)direction=Vector3.UnitZ;
            }
            var tilt=new Vector3(-direction.Z,0,direction.X);
            float a=MathF.Asin(Math.Clamp(y/length,-1,1))-MathF.Asin(Math.Clamp(offset.Y/length,-1,1));
            return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Normalize(tilt),a)*now);
        }
        // The narrow first bend opens gradually as the braid approaches the hem.
        static float Side(int i,float spread)=>i switch {
            0=>.193f*spread,1=>.122f*spread,2=>.092f*spread,3=>.138f*spread,
            4=>.233f*spread,5=>.283f*spread,6=>.21f*spread,_=>.17f
        };
        static Quaternion Curve(Quaternion pose,Vector3 link,Vector3 incoming){
            var v=Vector3.Normalize(Vector3.Transform(link,pose));
            float projection=Vector3.Dot(incoming,v);
            if(projection>=.12f)return pose;
            var transverse=v-incoming*projection;
            if(transverse.LengthSquared()<1e-6f)return pose;
            var goal=Vector3.Normalize(transverse)*.9927739f+incoming*.12f;
            var bend=Quaternion.Normalize(new Quaternion(Vector3.Cross(v,goal),1+Vector3.Dot(v,goal)));
            return Quaternion.Normalize(bend*pose);
        }
        static Quaternion Skirt(Quaternion pose,Vector3 link,float minimum){
            var v=Vector3.Normalize(Vector3.Transform(link,pose));
            if(-v.X>=minimum)return pose;
            Vector3 radial=new(0,v.Y,v.Z);
            if(radial.LengthSquared()<1e-6f)radial=-Vector3.UnitY;
            var goal=Vector3.Normalize(radial)*MathF.Sqrt(1-minimum*minimum)-minimum*Vector3.UnitX;
            var bend=Quaternion.Normalize(new Quaternion(Vector3.Cross(v,goal),1+Vector3.Dot(v,goal)));
            return Quaternion.Normalize(bend*pose);
        }
        internal void Trail(Pose[] p,int[] parent,float dt,float width,Span<Matrix4x4> world,Span<Quaternion> axes){
            bool follow=ready&&dt>=0&&dt<=.15f;
            outside=follow?MathF.Max(width,outside-dt*1.40f):width;
            Vector3 incoming=default;
            for(int i=Start;i<=End;i++){
                int index=i-Start;
                var from=follow?previous[index]:axes[i];
                var aim=follow?Tip(from,axes[i],dt,index*.1f):axes[i];
                Vector3 anchor=Vector3.Transform(p[i].P,world[parent[i]]);
                if(i!=End){
                    Vector3 link=p[i+1].P;
                    // The train is behind the forward shoulder. Restore the
                    // full bend only once each link is clear in depth.
                    float free=Math.Clamp((anchor.Z-2.45f)*.55f,0,1);
                    free=free*free*(3-2*free);
                    if(free<1)aim=Skirt(aim,link,Side(index,outside)*(1-free)-.70f*free);
                    if(i>Start)aim=Curve(aim,link,incoming);
                    aim=Aim(aim,link,Vector3.Transform(link,from),Radius(i+1)-anchor.Y);
                    incoming=Vector3.Normalize(Vector3.Transform(link,aim));
                }
                var local=Quaternion.Normalize(Quaternion.Conjugate(axes[parent[i]])*aim);
                p[i]=new Pose(p[i].P,local,p[i].S);
                Locate(i,p,parent,world,axes);
            }
        }
        internal void EndStep(ReadOnlySpan<Quaternion> pose){
            pose.Slice(Start,previous.Length).CopyTo(previous);
            ready=true;
        }
    }
}
