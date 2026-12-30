using System;
using System.IO;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

// The centre of this fixed wing is the actual Hull bone, not an invented
// landing skid. The flight volume, the visible model and the shot tree all
// rotate about it. No pose is implied until the host has admitted the flight.
public sealed class ThunderHull
{
    public const string Key="Thunderbolt.kit";
    internal const int Index=4;
    public static readonly Vector3 Heart=new(0,0,1);
    static readonly Vector4[] Pods={
        new(0,.24f,4.5f,2.34f),new(0,.25f,2,2.46f),new(0,.15f,-1.2f,2.88f),
        new(0,.5f,-3.25f,2.47f),new(0,.95f,-5.8f,2.40f),new(0,1,-7.95f,2.35f),
        new(2,.1f,2,2.65f),new(2,.06f,-1.7f,2.72f),new(3.9f,-.55f,.8f,2.68f),
        new(6.15f,-.99f,.74f,2.34f),new(1.82f,.76f,-6.18f,2.09f),
        new(-2,.1f,2,2.65f),new(-2,.06f,-1.7f,2.72f),new(-3.9f,-.55f,.8f,2.68f),
        new(-6.15f,-.99f,.74f,2.34f),new(-1.82f,.76f,-6.18f,2.09f)
    };
    readonly ImpactTree tree;
    Vector3 centre;
    Quaternion inverse;
    public bool Active {get;private set;}
    public int Triangles=>tree.Count;
    public int ArrayBytes=>tree.Bytes;
    public float Radius=>tree.Bound;
    public Vector3 Centre=>centre;

    public ThunderHull(Stream data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var model=new Shape();
        Shell.Read(data,Index,model);
        tree=model.Tree??throw new InvalidDataException("Missing fighter");
        if(tree.Bound is <8.8f or >9.8f)throw new InvalidDataException("Flight envelope");
    }

    public void Set(Aircraft pose)
    {
        if(!Sane(pose.Feet)||!Unit(pose.Rotation)||!Sane(pose.Velocity))
            throw new ArgumentException("Invalid fighter pose");
        centre=pose.Feet;
        inverse=Quaternion.Conjugate(Quaternion.Normalize(pose.Rotation));
        Active=true;
    }
    public void Clear()=>Active=false;

    // Broad-phase motion and exact external shots share the same closed
    // surface. The fitted inner box covers the solid core for embedded starts.
    public float Reach(Vector3 start,Vector3 axis,float limit,float radius,bool projectile,out Part part)
    {
        part=Part.None;
        if(!Active||!Sane(start)||!(Abs(axis.LengthSquared()-1)<.002f)||
           !(limit>0)||!(radius>=0)||!float.IsFinite(limit+radius))return limit;
        var r=start-centre;
        float along=Math.Clamp(-Dot(r,axis),0,limit),width=Radius+radius+.008f;
        if((r+axis*along).LengthSquared()>width*width)return limit;
        var p=Transform(r,inverse);
        var d=Transform(axis,inverse);
        if(Abs(p.X)<.64f && p.Y is >-.81f and <.73f && p.Z is >-2.32f and <3.55f)
        {
            part=Part.Hull;
            return 0;
        }
        float travel=tree.Cast(p,d,limit,radius);
        if(travel<limit)
        {
            var hit=p+d*travel;
            float x=Abs(hit.X);
            part=hit.Z< -4?Part.Tail:x>2.55f?Part.Wing:
                hit.Z>4.55f&&x>.5f?Part.Gun:x>1.22f?Part.Engine:Part.Hull;
        }
        return travel;
    }

    static Vector3 CentreOf(Vector4 p)=>new(p.X,p.Y,p.Z);
    internal static bool Free(IFlightWorld world,Aircraft a,Aircraft b)
    {
        // The swept chord of each centre is inflated by the exact maximum
        // arc error at this angular step. Large rotations are never skipped.
        float dot=Abs(Quaternion.Dot(a.Rotation,b.Rotation));
        float arc=1-Min(1,dot);
        foreach(var p in Pods)
        {
            var seat=CentreOf(p);
            var from=a.Feet+Transform(seat,a.Rotation);
            var to=b.Feet+Transform(seat,b.Rotation);
            float radius=p.W+.004f+arc*seat.Length();
            if(Max(Abs(to.X),Abs(to.Z))+radius>Airframe.Edge || to.Y+radius>Airframe.Ceiling ||
               !(world.Height(to.X,to.Z)<=to.Y-radius))return false;
            var shift=to-from;
            float travel=shift.Length();
            var dir=travel>.00001f?shift/travel:UnitY;
            float reach=Max(travel,.002f);
            float clear=world.Sweep(from,dir,reach,radius);
            if(!float.IsFinite(clear)||clear<reach-.00005f)return false;
        }
        return true;
    }

    internal static bool Contains(Vector3 a,Vector3 b,Vector3 c,int depth=2)
    {
        // Convexity proves the entire subtriangle is covered when its three
        // vertices are in one sphere. Avoid gaps between probe centres.
        foreach(var gauge in Pods)
        {
            var v=CentreOf(gauge);
            float r=gauge.W-.035f;
            if(DistanceSquared(a,v)<=r*r && DistanceSquared(b,v)<=r*r && DistanceSquared(c,v)<=r*r)
                return true;
        }
        if(depth<=0)return false;
        var x=(a+b)*.5f; var y=(b+c)*.5f; var z=(c+a)*.5f;
        return Contains(a,x,z,depth-1)&&Contains(x,b,y,depth-1)&&
            Contains(z,y,c,depth-1)&&Contains(x,y,z,depth-1);
    }

    sealed class Shape : Shell.IBuilder
    {
        internal ImpactTree Tree;
        Vector3[] vertices;
        public void Texture(int id,int w,int h,bool linear,int mips,byte[] blocks) { }
        public void Surface(int id,int pigment,int normal,int belt) { }
        public void Begin(int joint,Vector3[] p,Vector3[] normals,Vector2[] uv,int sections)
        {
            if(joint!=0||p.Length!=2494||sections!=1||Tree!=null)
                throw new InvalidDataException("Unexpected fighter geometry");
            vertices=p;
        }
        public void Batch(int joint,int index,int material,int[] ix)
        {
            if(ix.Length!=1587*3)throw new InvalidDataException("Fighter triangles");
            var faces=new Facet[ix.Length/3];
            for(int j=0,i=0;j<faces.Length;j++,i+=3)
            {
                var a=vertices[ix[i]];var b=vertices[ix[i+1]];var c=vertices[ix[i+2]];
                if(!Contains(a,b,c))throw new InvalidDataException("Uncovered flight surface");
                faces[j]=new Facet(a,b,c);
            }
            Tree=new ImpactTree(0,faces);
        }
        public void End(int joint)=>vertices=null;
    }
}
