using System;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using Princeps.Field;
using Princeps.Sunreach;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// The infantry follows the painted triangle and sweeps the same geometry seen
// from the air. RTS holes between ramps are not treated as invisible walls.
internal sealed partial class Sand : IOutdoor,IFlightWorld
{
    const int Side=Grid;
    const float Pitch=Spacing;
    readonly float[] y;
    readonly Vector2[] lava;
    internal readonly Screen Walls,Earth;
    internal Action<Discharge> OnShot {get;set;}
    internal Func<Vector3,Vector3,float,float,float> Dynamic {get;set;}
    internal Func<float,float,float> Horizon {get;set;}

    internal Sand(Stream file)
    {
        using var r=new BinaryReader(file);
        if(System.Text.Encoding.ASCII.GetString(r.ReadBytes(8))!="F30SAND1")throw new InvalidDataException("Surface file");
        int raw=r.ReadInt32(),edge=r.ReadInt32(),wall=r.ReadInt32(),earth=r.ReadInt32();
        if(raw!=24+Side*Side*4||edge!=224||wall<48||earth<48||file.Length!=24L+raw+edge*8+wall+earth)
            throw new InvalidDataException("Invalid desert mesh");
        if(r.ReadInt32()!=0x47414941||r.ReadInt32()!=Side||Abs(2*r.ReadSingle()-Pitch)>.0001f ||
           Abs(r.ReadSingle()+Pitch)>.0001f||Abs(r.ReadSingle()-Pitch*2)>.0001f||r.ReadSingle()!=560)
            throw new InvalidDataException("Sunreach coordinate system");
        y=MemoryMarshal.Cast<byte,float>(r.ReadBytes(raw-24)).ToArray();
        baseLevel=(float[])y.Clone();
        lava=MemoryMarshal.Cast<byte,Vector2>(r.ReadBytes(edge*8)).ToArray();
        using var a=new MemoryStream(r.ReadBytes(wall));
        using var b=new MemoryStream(r.ReadBytes(earth));
        Walls=new Screen(a);
        Earth=new Screen(b);
    }

    internal float Terrain(float x,float z)
    {
        float u=(x+Pitch)/Pitch+280, v=(-z-Pitch*2)/Pitch+280;
        int a=(int)u,b=(int)v;
        if(a<0||a>=Side-1||b<0||b>=Side-1)return -294;
        u-=a;v-=b;
        int i=a*Side+b;
        return u+v<=1?y[i]*(1-u-v)+y[i+Side]*u+y[i+1]*v:
                       y[i+Side+1]*(u+v-1)+y[i+1]*(1-u)+y[i+Side]*(1-v);
    }

    internal bool Molten(Vector3 p)
    {
        if(p.Y>78.7f||Abs(p.X)>200||Abs(p.Z)>200)return false;
        var a=lava[^1];
        bool inside=false;
        foreach(var b in lava)
        {
            if((a.Y>p.Z)!=(b.Y>p.Z) && p.X<(b.X-a.X)*(p.Z-a.Y)/(b.Y-a.Y)+a.X)inside=!inside;
            a=b;
        }
        return inside;
    }

    public float Height(float x,float z)
    {
        float floor=Terrain(x,z);
        if(Molten(new(x,floor,z)))floor=Max(floor,78.48f);
        return Horizon==null?floor:Max(floor,Horizon(x,z));
    }

    internal float Footing(Vector3 p,float up)
    {
        float h=Terrain(p.X,p.Z);
        float top=p.Y+up;
        float span=Min(Max(top-h,0)+.06f,436);
        if(top<=h||span<.06f)return h;
        float hit=Walls.Trace(new(p.X,top,p.Z),-UnitY,span,0);
        return hit<span?Max(h,top-hit):h;
    }

    public bool Ground(Vector3 p,out float floor)
    {
        floor=Footing(p,1.74f);
        return float.IsFinite(floor) && floor>-59f && Abs(p.X)<1258.8f&&Abs(p.Z)<1258.8f;
    }

    public bool Top(Vector3 p,float limit,out float floor)
    {
        floor=Footing(p,limit+.01f);
        return floor>-59f && floor<=p.Y+limit+.01f;
    }

    public float Reach(Vector3 origin,Vector3 unit,float max,float radius)
    {
        if(max<=0||!float.IsFinite(max+origin.LengthSquared()+unit.LengthSquared()+radius))return 0;
        float bound=Walls.Trace(origin,unit,max,radius);
        bound=Earth.Trace(origin,unit,bound,radius);
        return Dynamic==null?bound:Dynamic(origin,unit,bound,radius);
    }

    float IFlightWorld.Sweep(Vector3 origin,Vector3 unit,float limit,float radius)=>Reach(origin,unit,limit,radius);
    public void Fire(Discharge shot)=>OnShot?.Invoke(shot);

    public bool Headroom(Vector3 p,float oldHeight,float newHeight,float width)
    {
        float delta=newHeight-oldHeight;
        if(delta<=.0001f)return true;
        return Reach(p+UnitY*(oldHeight-width),UnitY,delta,width)>=delta-.0001f;
    }

    public bool Sweep(Vector3 from,Vector3 to,float body,float width)
    {
        var d=to-from;
        float distance=d.Length();
        if(distance<.00001f)return true;
        var axis=d/distance;
        // The lower auto-step band is handled by Footing and Grade. Sweep
        // remaining height in overlapping spheres, including a raised weapon.
        int n=Math.Max(1,(int)Ceiling((body-2*width)/(width*1.71f)));
        for(int i=0;i<=n;i++)
        {
            var p=from+UnitY*(width+Max(0,body-2*width)*(i/(float)n));
            if(Walls.Trace(p,axis,distance,width)<distance-.00001f)return false;
            if(Dynamic!=null && Dynamic(p,axis,distance,width)<distance-.00001f)return false;
        }
        return true;
    }

    public bool Clearance(Vector3 from,Vector3 to,float height,float radius)
    {
        int steps=Math.Max(1,(int)Ceiling(Distance(from,to)/.10f));
        for(int n=0;n<=steps;n++)
        {
            Vector3 p=Lerp(from,to,n/(float)steps);
            float floor=Terrain(p.X,p.Z);
            if(floor>p.Y+.075f||floor<-59f)return false;
            float span=height-radius-.076f;
            if(Reach(p+UnitY*(radius+.076f),UnitY,span,radius)<span-.01f)return false;
        }
        return Sweep(from+UnitY*.068f,to+UnitY*.068f,height-.068f,radius);
    }
}
