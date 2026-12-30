using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

public enum Part : byte
{
    None, Hull, Cabin, Floor, Ramp, Door, Canopy, Wing, Engine, Tail, Rotor,
    Skid, Track, Turret, Gun, Plough
}

// One instance per machine. Set and read on the simulation thread. All body
// coordinates are expressed in the original skid or tread datum. Queries are
// entirely passive and contain no ownership, fire, health or sight logic.
public sealed partial class MachineHull
{
    [Flags]
    enum Use : byte { Moving=1, Shot=2, Walker=4, Support=8, All=Moving|Shot|Walker }

    readonly struct Solid
    {
        internal readonly Vector3 Centre,Half;
        internal readonly Quaternion Undo;
        internal readonly float Skin,Bound;
        internal readonly Part Tag;
        internal readonly Use Mask;

        internal Solid(Part tag,Vector3 centre,Vector3 extent,Quaternion turn,float skin,Use mask)
        {
            Tag=tag;
            Centre=centre;
            Half=extent;
            Undo=Quaternion.Conjugate(turn);
            Skin=skin;
            Bound=extent.Length()+skin;
            Mask=mask;
        }
    }

    readonly Solid[] pieces=new Solid[128];
    readonly int fixedCount;
    readonly float restBound;
    Vector3 centre;
    Quaternion basis;
    float envelope;
    int count;
    bool ready,passage;

    // These private partial methods disappear when only Runtime is compiled.
    // The optional Precise sources consume the same pose and asset streams.
    partial void FitSkin(Tank tank);
    partial void FitSkin(float doors,float ramp,RotorMotion motion);
    partial void Surface(Vector3 p,Vector3 axis,float radius,ref float limit,ref Part part,ref bool active);

    public Machine Kind { get; }
    public int Count => ready ? count : 0;
    public Vector3 Centre => centre;
    public float Bound => ready ? envelope : 0;

    public MachineHull(Machine kind)
    {
        Kind=kind;
        switch (kind)
        {
            case Machine.Baneblade: BanebladeBody();break;
            case Machine.KillBursta: BurstaBody();break;
            case Machine.Valkyrie: GuardBody();break;
            case Machine.Warkopta: OrkBody(true);break;
            case Machine.Deffkopta: OrkBody(false);break;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
        fixedCount=count;
        restBound=envelope;
    }

    void Add(Part part,Vector3 centre,Vector3 half,Quaternion q,float radius,Use mask)
    {
        if (count==pieces.Length || half.X<0 || half.Y<0 || half.Z<0 || radius<0)
            throw new InvalidOperationException("Hull primitive");
        var item=new Solid(part,centre,half,q,radius,mask);
        pieces[count++]=item;
        envelope=Max(envelope,centre.Length()+item.Bound+.015f);
    }

    void Block(Part part,Vector3 centre,Vector3 half,Quaternion turn,float round=0,Use mask=Use.All)
    {
        float r=Min(round,Min(half.X,Min(half.Y,half.Z)));
        Add(part,centre,half-new Vector3(r),turn,r,mask);
    }

    void Box(Part part,float x0,float y0,float z0,float x1,float y1,float z1,float round=0,Use mask=Use.All)
    {
        Vector3 a=new(x0,y0,z0),b=new(x1,y1,z1);
        Block(part,(a+b)*.5f,Vector3.Abs(b-a)*.5f,Quaternion.Identity,round,mask);
    }

    // Rotate +Z onto the axis, using a stable perpendicular for antipodes.
    static Quaternion Along(Vector3 direction)
    {
        float h=Sqrt(direction.X*direction.X+direction.Y*direction.Y);
        if (h<1e-7f) return direction.Z<0 ? new Quaternion(1,0,0,0) : Quaternion.Identity;
        var axis=new Vector3(-direction.Y/h,direction.X/h,0);
        return Quaternion.CreateFromAxisAngle(axis,Atan2(h,direction.Z));
    }

    void Tube(Part tag,Vector3 a,Vector3 b,float radius,Use mask=Use.All)
    {
        var v=b-a;
        Add(tag,(a+b)*.5f,UnitZ*(v.Length()*.5f),Along(v),radius,mask);
    }

    void Begin(Vector3 p,Quaternion turn)
    {
        ready=false;
        if (!Sane(p) || !Unit(turn)) throw new ArgumentException("Invalid machine pose");
        centre=p;
        basis=Quaternion.Conjugate(Quaternion.Normalize(turn));
        count=fixedCount;
        envelope=restBound;
        passage=false;
    }

    public void Clear() => ready=false;

    public void Set(Tank tank)
    {
        ArgumentNullException.ThrowIfNull(tank);
        if ((tank.IsOrk ? Machine.KillBursta : Machine.Baneblade)!=Kind)
            throw new ArgumentException("Wrong hull for this tank");
        Begin(tank.State.Feet,tank.State.Rotation);
        if (tank.IsOrk) OrkGuns(tank);
        else GuardGuns(tank);
        FitSkin(tank);
        ready=true;
    }

    public void Set(Aircraft pose,float doors=0,float ramp=0,RotorMotion motion=null)
    {
        if (Kind is Machine.Baneblade or Machine.KillBursta) throw new InvalidOperationException("Use Set(tank)");
        Begin(pose.Feet,pose.Rotation);
        float slide=Math.Clamp(Safe(doors),0,1);
        float angle=Math.Clamp(Safe(ramp),0,1);
        if (Kind!=Machine.Deffkopta)
        {
            passage=angle>=.9998f;
            if (Kind==Machine.Valkyrie) GuardDoors(slide,angle);
            else OrkDoors(slide,angle);
        }
        if (Kind!=Machine.Valkyrie) RotorParts(Kind==Machine.Warkopta,motion);
        FitSkin(slide,angle,motion);
        ready=true;
    }

    static bool Near(Vector3 from,Vector3 unit,float range,float size)
    {
        float t=Math.Clamp(-Dot(from,unit),0,range);
        return (from+t*unit).LengthSquared()<=size*size;
    }

    // Omit the firing vehicle or the moving self at the host. Radius zero is
    // a mathematical ray. Positive radii trace a sphere, including at corners.
    public float Reach(Vector3 start,Vector3 unitDirection,float limit,float radius,bool projectile,out Part part)
    {
        part=Part.None;
        if (!ready || !(limit>0 && radius>=0) || !float.IsFinite(limit+radius) ||
            !Sane(start) || !Sane(unitDirection)) return limit;
        float m=unitDirection.LengthSquared();
        if (m<1e-12f) return limit;
        if (Abs(m-1)>1e-6f) unitDirection/=Sqrt(m);
        Vector3 p=start-centre;
        if (!Near(p,unitDirection,limit,envelope+radius)) return limit;
        p=Transform(p,basis);
        var unit=Transform(unitDirection,basis);
        Use mask=projectile ? Use.Shot : Use.Moving;
        float bound=limit;
        if (projectile)
        {
            bool active=false;
            Surface(p,unit,radius,ref bound,ref part,ref active);
            if (active) return bound;
        }
        for (int i=0;i<count;i++)
        {
            ref readonly Solid item=ref pieces[i];
            var rel=p-item.Centre;
            if ((item.Mask&mask)==0 || !Near(rel,unit,bound,item.Bound+radius+.002f)) continue;
            float t=HullMath.Hit(Transform(rel,item.Undo),Transform(unit,item.Undo),item.Half,
                                 item.Skin+radius,bound);
            if (t>=bound) continue;
            part=item.Tag;
            if (t<=0) return 0;
            bound=t;
        }
        return bound;
    }

    // Treat the ramp as support only on its legal walking side, never for a
    // projectile or another vehicle. Test the seam as well as both end feet.
    bool Supported(Vector3 a,Vector3 b)
    {
        bool guard=Kind==Machine.Valkyrie;
        float deck=guard ? 2.39f : 1;
        float hinge=guard ? -3.45f : -6;
        if (Min(a.Y,b.Y)>=deck-.018f) return true;
        if (!passage) return false;
        float incline=deck/(9.5f+hinge);
        if (a.Y<Math.Clamp((a.Z+9.5f)*incline,0,deck)-.018f ||
            b.Y<Math.Clamp((b.Z+9.5f)*incline,0,deck)-.018f) return false;
        if ((a.Z-hinge)*(b.Z-hinge)<0)
        {
            float t=(hinge-a.Z)/(b.Z-a.Z);
            if (a.Y+(b.Y-a.Y)*t<deck-.025f) return false;
        }
        return true;
    }

    public bool Allows(Vector3 feet,Vector3 toFeet,float height,float radius)
        => Allows(feet,toFeet,height,radius,out _);

    public bool Allows(Vector3 feet,Vector3 toFeet,float height,float radius,out Part obstacle)
    {
        obstacle=Part.None;
        if (!Sane(feet) || !Sane(toFeet) || !float.IsFinite(height+radius) ||
            !(radius>0 && height>=2*radius)) return false;
        if (!ready) return true;
        Vector3 start=feet-centre, delta=toFeet-feet;
        float travel=delta.Length();
        var mid=start+UnitY*(height*.5f);
        var axis=travel>1e-6f ? delta/travel : Zero;
        if (!Near(mid,axis,travel,envelope+.5f*height)) return true;
        Vector3 baseFeet=Transform(start,basis);
        Vector3 up=Transform(UnitY,basis);
        Vector3 step=Transform(delta,basis);
        var bottom=baseFeet+radius*up;
        float body=height-2*radius;
        bool above=(Kind is Machine.Valkyrie or Machine.Warkopta) && Supported(baseFeet,baseFeet+step);
        var middle=baseFeet+up*(height*.5f);
        var dir=Transform(axis,basis);
        for (int i=0;i<count;i++)
        {
            ref readonly var item=ref pieces[i];
            if ((item.Mask&Use.Walker)==0 || above && (item.Mask&Use.Support)!=0) continue;
            if (!Near(middle-item.Centre,dir,travel,item.Bound+.5f*height+.002f)) continue;
            if (HullMath.Body(Transform(bottom-item.Centre,item.Undo),Transform(step,item.Undo),
                Transform(up,item.Undo),body,item.Half,radius+item.Skin))
            {
                obstacle=item.Tag;
                return false;
            }
        }
        return true;
    }
}
