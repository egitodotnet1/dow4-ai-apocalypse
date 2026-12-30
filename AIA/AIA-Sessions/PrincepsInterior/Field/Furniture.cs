using System;
using System.Collections.Generic;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Original surface details fitted over the supplied geometry. Coordinates are in millimetres in its grip frame.
// No change to the simulated bore, ballistics, collision length, order cadence or weapon ID.
public sealed partial class Furniture
{
    public readonly record struct Finish(string Name,int R,int G,int B,float Metal,float Gloss);
    public readonly record struct SurfacePoint(Vector3 Position,Vector3 Normal);
    public readonly Finish[] Palette={
        new("Parkerised steel",49,54,58,.78f,.46f), new("Worn chamfer",127,129,125,.80f,.57f),
        new("Ceramic black",22,25,26,.29f,.34f), new("Brass",171,124,60,.82f,.48f),
        new("Lens coating",19,64,74,.56f,.94f), new("Oxide",117,42,30,.34f,.4f)
    };
    public readonly List<SurfacePoint> Points=new();
    public readonly List<int>[] Triangles;
    public readonly Weapon Kind;
    public Furniture(Weapon kind):this(kind==Weapon.Sniper?Assembly.Body:Assembly.Empty)
    {
        Kind=kind;
    }

    void Face(int finish,Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 left,Vector3 right)
    {
        int start=Points.Count;
        Points.Add(new(a*.001f,left));
        Points.Add(new(b*.001f,right));
        Points.Add(new(c*.001f,right));
        Points.Add(new(d*.001f,left));
        var tris=Triangles[finish];
        tris.Add(start);tris.Add(start+1);tris.Add(start+2);
        tris.Add(start+2);tris.Add(start+3);tris.Add(start);
    }

    // Profiles can face either way. Preserve the steps between knurled rings and the recessed ocular.
    void Revolve(Vector3 center,Quaternion axis,int sides,params (float z,float r,int finish)[] profile)
    {
        Vector3 along=Transform(UnitZ,axis);
        Vector3 Radial(int j)
        {
            float angle=2*MathF.PI*j/sides;
            return Transform(new Vector3(MathF.Cos(angle),MathF.Sin(angle),0),axis);
        }
        for(int k=1;k<profile.Length;k++)
        {
            var a=profile[k-1]; var b=profile[k];
            float dz=b.z-a.z,dr=b.r-a.r;
            if(MathF.Abs(dz)+MathF.Abs(dr)<.0001f) continue;
            for(int j=0;j<sides;j++)
            {
                Vector3 u=Radial(j),v=Radial((j+1)%sides);
                Vector3 n=Normalize(u*dz-along*dr),m=Normalize(v*dz-along*dr);
                if(sides<=12) m=n=Normalize(m+n);
                var low=center+along*a.z;var high=center+along*b.z;
                Face(b.finish,low+u*a.r,low+v*a.r,high+v*b.r,high+u*b.r,n,m);
            }
        }
    }

    void Panel(Vector3 where,Vector3 size,Quaternion rotation,int finish)
    {
        Vector3 x=Transform(UnitX,rotation),y=Transform(UnitY,rotation),z=Transform(UnitZ,rotation);
        Vector3 a=x*size.X*.5f,b=y*size.Y*.5f,c=z*size.Z*.5f;
        void Side(Vector3 center,Vector3 along,Vector3 rise,Vector3 n)
        {
            var p=center+where;
            Face(finish,p-along-rise,p+along-rise,p+along+rise,p-along+rise,n,n);
        }
        Side(c,a,b,z);Side(-c,-a,b,-z);
        Side(a,b,c,x);Side(-a,-b,c,-x);
        Side(b,c,a,y);Side(-b,-c,a,-y);
    }
    void Ring(Vector3 origin,Quaternion axis,float center,float radius,float thickness,int material,int edges=32)
    {
        float a=center-thickness*.5f,b=center+thickness*.5f;
        float bevel=Math.Min(1.2f,thickness*.22f);
        Revolve(origin,axis,edges,
            (a,radius-4,0),(a,radius-bevel,material),(a+bevel,radius,1),
            (b-bevel,radius,material),(b,radius-bevel,material),(b,radius-4,2));
    }
    void Graduation(Vector3 origin,Quaternion axis,float z,float r,int count,int interval,float width,float longMark)
    {
        for(int i=0;i<count;i++)
        {
            var q=axis*Quaternion.CreateFromAxisAngle(UnitZ,i*2*MathF.PI/count);
            bool major=i%interval==0;
            var at=origin+Transform(new Vector3(r,0,z),q);
            Panel(at,new(.95f,major?width*1.4f:width,major?longMark:longMark*.64f),q,major?3:2);
        }
    }

    void Optics()
    {
        var flat=Quaternion.Identity;
        var optic=new Vector3(.16f,205,0);
        Revolve(optic,flat,48,(-28,.07f,4),(-27.9f,12,4),(-27.65f,19,4),(-27.3f,22,4),
            (-27.3f,22.45f,3),(-32.8f,23.1f,2),(-34.4f,24,7),(-34.4f,27.8f,0),
            (-33,29,1),(-29,29,2),(-26,29.6f,5),(-19,29.6f,0),(-17,30.3f,7),
            (-3,30.3f,0),(1,27.6f,7),(37,27.6f,0),(44,24,5),(71,24,0),
            (74,25,7),(79,25,2),(80,23,1),(182,23,0),(202,29.6f,5),(209,29.6f,7),
            (210,31,1),(221,34,0),(259,34,5),(266,35,7),(291,35,0),(295,34,7),
            (296,31,2),(269,29,2),(268,26,0),(264,.08f,2));
        // Knurling, rear index and the two dark compression collars.
        Ring(optic,flat,-10,31.45f,13,0,40);
        Graduation(optic,flat,-10,31.48f,44,4,1.6f,9.4f);
        Ring(optic,flat,5.8f,28.45f,2.4f,3,36);
        Ring(optic,flat,26,28.7f,13,2,36);
        Graduation(optic,flat,26,28.83f,36,6,1.2f,8);
        Ring(optic,flat,141,26.7f,24,5);
        Ring(optic,flat,206,31.23f,7,2,36);
        Ring(optic,flat,254,35.3f,5,7,40);
        Ring(optic,flat,275,36,5.2f,0,40);
        // Sloped sun hood. Its open bottom and the lip around the objective
        // remain visible from the front or from above the shoulder.
        const int steps=40;
        for(int i=0;i<steps;i++)
        {
            Vector3 Radial(int j)=>new(MathF.Cos(j*2*MathF.PI/steps),MathF.Sin(j*2*MathF.PI/steps),0);
            var u=Radial(i);
            var v=Radial(i+1);
            var rear=optic+UnitZ*286;
            var a=optic+UnitZ*(326+u.Y*28);
            var b=optic+UnitZ*(326+v.Y*28);
            Face(5,rear+u*35.6f,rear+v*35.6f,b+v*35.6f,a+u*35.6f,u,v);
            var normal=Normalize(new Vector3(0,-28,35.6f));
            Face(7,a+u*35.6f,b+v*35.6f,b+v*32.9f,a+u*32.9f,normal,normal);
            Face(2,rear+v*32.9f,rear+u*32.9f,a+u*32.9f,b+v*32.9f,-v,-u);
        }
        var elevation=new Vector3(0,205,141);
        var up=Quaternion.CreateFromAxisAngle(UnitX,-MathF.PI*.5f);
        var left=Quaternion.CreateFromAxisAngle(UnitY,-MathF.PI*.5f);
        foreach(var axle in new[]{up,left})
        {
            Revolve(elevation,axle,28,(13,19,0),(26,19,0),(28,17,7),(33,17,2),(36,18,7),
                (46,18,0),(48,16.3f,7),(48,10,0),(48.35f,9.5f,3),(48.35f,.09f,2));
            Graduation(elevation,axle,41,18.15f,24,6,1.45f,7.5f);
            Ring(elevation,axle,30,17.7f,2.4f,7,24);
        }
        // Fluted shield around the objective with one cut-away sun visor.
        for(int j=0;j<10;j++)
        {
            var q=Quaternion.CreateFromAxisAngle(UnitZ,j*MathF.PI*.2f);
            var p=optic+Transform(new Vector3(34,0,250),q);
            Panel(p,new(9,12,67),q,0);
            Panel(p+Transform(new Vector3(4,0,1),q),new(3,8,59),q,7);
        }
        foreach(int side in new[]{-1,1})
        {
            Panel(new(side*33.2f,224,303),new(1.4f,4.8f,15),flat,2);
            Fastener(side,30,185,87,6,true);
        }
        // A single saddle, recessed into the top flats.
        foreach(float z in new[]{53,107})
        {
            Ring(optic,flat,z,29.6f,16,5,36);
            Panel(new(0,180,z),new(43,26,30),flat,5);
            Panel(new(0,178,z),new(57,12,18),flat,7);
        }
        Housing(7,0,1,(39,25,162,180,5),(54,29,164,185,6),(112,29,164,185,6),(122,23,161,175,6));
        foreach(int side in new[]{-1,1})Fastener(side,27,172,68,5.5f,true);
    }
}
