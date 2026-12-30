using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Sunreach;

// A flat tread in the carrier's or street's local frame. Raise a boot
// only if the deformed sole crosses support. Swing phases stay airborne.
// Both leg bones keep their measured length. The hip, rifle and physical
// capsule never move to accommodate a soft knee.
internal sealed class BootPlant
{
    static readonly ConditionalWeakTable<InfantrySkin,BootPlant> Cache=new();
    internal static BootPlant For(InfantrySkin rig)=>Cache.GetValue(rig,static s=>new BootPlant(s));

    readonly Shoe left,right;

    BootPlant(InfantrySkin model)
    {
        int hip=model.Joints switch
        {
            19=>11, 23=>2, 33=>27, _=>throw new ArgumentException("Unknown section legs")
        };
        int knee=model.Joints==19?13:model.Joints==33?22:3;
        int ankle=model.Joints==19?15:model.Joints==33?9:4;
        int second=model.Joints==23?3:1;
        left=new Shoe(model,hip,knee,ankle);
        right=new Shoe(model,hip+second,knee+second,ankle+second);
    }

    internal void Fit(PoseKey[] p)
    {
        left.Align(p);
        right.Align(p);
    }

    readonly struct Shoe
    {
        readonly int hp,kn,ft;
        readonly record struct Sample(Vector3 Boot,Vector3 Calf,float Weight);
        readonly Sample[] rim;

        internal Shoe(InfantrySkin mesh,int hip,int knee,int foot)
        {
            hp=hip;kn=knee;ft=foot;
            var points=new List<Sample>();
            for(int i=0;i<mesh.Position.Length;i++)
            {
                if(mesh.Position[i].Y>.27f)continue;
                for(int j=0;j<4;j++)
                {
                    var w=mesh.Influence[i];
                    float amount=j switch{0=>w.X,1=>w.Y,2=>w.Z,_=>w.W};
                    if(mesh.Indices[4*i+j]!=ft||amount<=.5f)continue;
                    // The Ork heel skin is shared with the shin. A rigid
                    // ankle-only sample misses the back edge by up to 1 cm.
                    if(amount<.99999f&&(j!=0||mesh.Indices[i*4+1]!=kn||amount+w.Y<.99999f))continue;
                    var local=new Sample(mesh.Position[i]-mesh.Rest[ft],mesh.Position[i]-mesh.Rest[kn],amount);
                    if(!points.Contains(local))points.Add(local);
                }
            }
            if(points.Count<6)throw new InvalidOperationException("Insufficient sole samples");
            rim=points.ToArray();
        }

        static PoseKey Swing(PoseKey bone,Vector3 at,Vector3 from,Vector3 to)
        {
            var axis=Cross(from,to);
            float w=Sqrt(from.LengthSquared()*to.LengthSquared())+Dot(from,to);
            if(w<1e-7f)return bone with{Pivot=at};
            var q=Quaternion.Normalize(new Quaternion(axis,w));
            return new(at,Quaternion.Normalize(q*bone.Turn));
        }

        internal void Align(PoseKey[] p)
        {
            float room=.15f;
            for(int i=0;i<3&&room>0;i++)
            {
                var leg=p[kn];
                var boot=p[ft];
                var up=Transform(UnitY,Quaternion.Conjugate(boot.Turn));
                var shin=Transform(UnitY,Quaternion.Conjugate(leg.Turn));
                float low=1;
                foreach(var v in rim)
                {
                    float a=Dot(up,v.Boot)+boot.Pivot.Y;
                    float b=Dot(shin,v.Calf)+leg.Pivot.Y;
                    low=Min(low,b+v.Weight*(a-b));
                }
                float lift=Min(room,.0015f-low);
                if(lift<=.0001f)return;
                Raise(p,lift);
                room-=lift;
            }
        }

        void Raise(PoseKey[] p,float lift)
        {
            var boot=p[ft];
            var a=p[hp].Pivot;
            var b=p[kn].Pivot;
            var c=boot.Pivot;
            var end=c+UnitY*lift;
            var u=b-a;
            var v0=c-b;
            var delta=end-a;
            float d=delta.Length();
            if(d<.02f)return;
            float l=u.LengthSquared(),r=v0.LengthSquared();
            float x=(d*d+l-r)/(2*d);
            float y=Sqrt(Max(0,l-x*x));
            var line=delta/d;
            var bend=u-line*Dot(line,u);
            if(bend.LengthSquared()<1e-7f)bend=UnitZ-line*line.Z;
            if(bend.LengthSquared()<1e-7f)return;
            var knee=a+line*x+Normalize(bend)*y;
            p[hp]=Swing(p[hp],a,u,knee-a);
            p[kn]=Swing(p[kn],knee,v0,end-knee);
            p[ft]=boot with {Pivot=end};
        }
    }
}
