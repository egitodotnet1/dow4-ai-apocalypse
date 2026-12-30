using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

public sealed partial class MachineHull
{
    readonly struct Pivot
    {
        internal readonly Vector3 Offset;
        internal readonly Quaternion Undo;
        internal readonly Part Tag;
        internal Pivot(Vector3 origin,Quaternion turn,Part tag)
        {
            Offset=origin;
            Undo=Quaternion.Conjugate(turn);
            Tag=tag;
        }
    }

    readonly ImpactSkin skin;
    readonly Pivot[] joints;
    public bool Precise => skin!=null;
    // Bits 0..7 follow the eight optional stowed parachutes. Leave zero
    // when these interactive pickups are managed independently by the host.
    public byte VisiblePacks {get;set;}

    public MachineHull(ImpactSkin art) : this(art?.Kind ?? throw new ArgumentNullException(nameof(art)))
    {
        skin=art;
        joints=new Pivot[25];
        joints[0]=new(Zero,Quaternion.Identity,Part.None);
    }

    void Expand()
    {
        foreach (var tree in skin.Trees)
            envelope=Max(envelope,tree.Bound+joints[tree.Joint].Offset.Length()+.01f);
    }

    partial void FitSkin(Tank tank)
    {
        if(skin==null) return;
        for (int i=1;i<=17;i++)
        {
            var key=(Joint)i;
            var m=tank.Pose(key);
            Part part=key switch
            {
                Joint.Turret => Part.Turret,
                Joint.Plough => Part.Plough,
                >=Joint.Stack1 and <=Joint.Stack4 => Part.Engine,
                _ => Part.Gun
            };
            joints[i]=new(m.Offset,m.Turn,part);
        }
        Expand();
    }

    partial void FitSkin(float doors,float ramp,RotorMotion motion)
    {
        if(skin==null) return;
        if (Kind==Machine.Valkyrie)
        {
            float up=Atan2(3.32f,4),down=-Atan2(2.39f,6.05f);
            float main=Sqrt(3.32f*3.32f+16);
            float extra=Sqrt(2.39f*2.39f+6.05f*6.05f)-main;
            var hinge=new Vector3(0,2.39f,-3.45f);
            var q=Quaternion.CreateFromAxisAngle(UnitX,up+(down-up)*ramp);
            var tip=new Vector3(0,-.05f*(1-ramp),-main+.235f+(1-ramp)*(extra+.33f));
            joints[1]=new(hinge,q,Part.Ramp);
            joints[2]=new(hinge+Transform(tip,q),q,Part.Ramp);
            for(int i=3;i<=6;i++)
                joints[i]=new(UnitZ*((i&1)==0 ? 1 : -1)*doors*1.454f,Quaternion.Identity,Part.Door);
            for(int i=7;i<=16;i++) joints[i]=new(Zero,Quaternion.Identity,Part.Cabin);
        }
        else
        {
            for(int i=18;i<22;i++)
            {
                var m=motion==null ? new Mechanism(Zero,Quaternion.Identity) : motion.Pose(i);
                joints[i]=new(m.Offset,m.Turn,Part.Rotor);
            }
            var angle=PI/2-(PI/2+Atan2(1,3.5f))*ramp;
            var hinge=Mechanism.Around(RotorMotion.Hinge,UnitX,angle);
            joints[22]=new(hinge.Offset,hinge.Turn,Part.Ramp);
            joints[23]=joints[24]=new(UnitZ*doors*RotorMotion.Slide,Quaternion.Identity,Part.Door);
        }
        Expand();
    }

    static float DistanceTo(Vector3 point,in Solid item)
    {
        var q=Vector3.Abs(Transform(point-item.Centre,item.Undo))-item.Half;
        return Vector3.Max(Zero,q).Length()+Min(0,Max(q.X,Max(q.Y,q.Z)))-item.Skin;
    }

    // Hits on a rigid mesh inherit the name of the nearest fitted structure.
    // The label has no effect on the hit distance or on gameplay permissions.
    Part NameAt(Vector3 point)
    {
        float best=.76f;
        Part name=Part.Hull;
        for(int i=0;i<fixedCount;i++)
        {
            ref readonly var item=ref pieces[i];
            if ((item.Mask&Use.Shot)==0) continue;
            float d=Abs(DistanceTo(point,item));
            if (d<best) {best=d;name=item.Tag;}
        }
        return name;
    }

    partial void Surface(Vector3 p,Vector3 axis,float radius,ref float limit,ref Part part,ref bool active)
    {
        if (skin==null) return;
        active=true;
        // Interior semantics are those of the authored solids. The rendered
        // donor meshes include open and overlapping surfaces.
        if (p.LengthSquared()<=envelope*envelope)
        {
            for (int i=0;i<count;i++)
            {
                ref readonly var item=ref pieces[i];
                if ((item.Mask&Use.Shot)==0 || DistanceTo(p,item)>0) continue;
                part=item.Tag;
                limit=0;
                return;
            }
        }
        int winner=-1;
        foreach(var tree in skin.Trees)
        {
            int id=tree.Joint;
            if (Kind==Machine.Valkyrie && id>=9 && (VisiblePacks & (1<<(id-9)))==0) continue;
            var m=joints[id];
            var start=id==0 ? p : Transform(p-m.Offset,m.Undo);
            var dir=id==0 ? axis : Transform(axis,m.Undo);
            float hit=tree.Cast(start,dir,limit,radius);
            if (hit>=limit) continue;
            winner=id;
            limit=hit;
            if(hit<=0) break;
        }
        if(winner>=0) part=winner==0 ? NameAt(p+axis*limit) : joints[winner].Tag;
    }
}
