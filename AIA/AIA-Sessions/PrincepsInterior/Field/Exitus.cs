using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// All coordinates in the trigger frame, in millimetres. Keep the receiver,
// stock carriage and barrel housing separate so the stock can actually slide.
public sealed partial class Furniture
{
    enum Assembly { Empty, Body, Barrel, Stock }

    Furniture(Assembly part)
    {
        Kind=Weapon.Sniper;
        if(part!=Assembly.Empty)Palette=new Finish[]{
            new("Blued steel",53,60,65,.71f,.50f),
            new("Honed edges",147,151,152,.78f,.57f),
            new("Graphite",24,27,32,.32f,.32f),
            new("Chased gold",213,155,83,.8f,.63f),
            new("Lens coating",19,64,74,.56f,.94f),
            new("Midnight armour",43,48,47,.54f,.435f),
            new("Port red",164,31,27,.29f,.63f),
            new("Satin titanium",121,124,122,.77f,.53f)
        };
        Triangles=new System.Collections.Generic.List<int>[Palette.Length];
        for(int i=0;i<Palette.Length;i++)Triangles[i]=new();
        switch(part)
        {
            case Assembly.Body:Optics();RearHousing();break;
            case Assembly.Barrel:ForeEnd();break;
            case Assembly.Stock:Butt();break;
        }
        if(Points.Count>64000)throw new InvalidOperationException("Exitus part too large "+part);
    }

    public static Furniture BarrelShroud()=>new(Assembly.Barrel);
    public static Furniture Carriage()=>new(Assembly.Stock);

    // Section along the barrel. The end faces are actual caps, kept behind the
    // sliding joint when the stock is open. Edges have their own surface normals.
    void Housing(int top,int finish,int trim,params (float z,float half,float bottom,float high,float bevel)[] path)
    {
        void Cap(Vector3[] ring,bool front)
        {
            for(int j=1;j<7;j+=2)
            {
                if(front)Face(finish,ring[0],ring[j],ring[j+1],ring[j+2],UnitZ,UnitZ);
                else Face(finish,ring[0],ring[j+2],ring[j+1],ring[j],-UnitZ,-UnitZ);
            }
        }
        Vector3[] last=null;
        foreach(var v in path)
        {
            if(v.high-v.bottom<=v.bevel*2 || v.half<=v.bevel || v.bevel<=0)
                throw new InvalidOperationException("Exitus section");
            var row=Crown(v.z,v.half,v.high,v.bottom,v.bevel);
            if(last==null)Cap(row,false);
            else Laminate(last,row,top,finish,trim);
            last=row;
        }
        Cap(last,true);
    }
    // Pressed parts on the side of a receiver. Points use (barrel axis,height)
    // pairs, in winding order. Each rim follows the silhouette into the face.
    void Relief(int side,float inset,float front,int finish,int edge,params (float z,float y)[] path)
    {
        int n=path.Length;
        if(n<4 || n%2!=0 || front<=inset)throw new InvalidOperationException("Exitus relief");
        var middle=Zero;
        foreach(var v in path)middle+=new Vector3(0,v.y,v.z);
        middle/=n;
        var outward=UnitX*side;
        Vector3 Point(int index,bool proud)
        {
            var p=path[index%n];
            var edgePoint=new Vector3(0,p.y,p.z);
            return (proud?Lerp(edgePoint,middle,.075f):edgePoint)+UnitX*(side*(proud?front:inset));
        }
        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 face,int material)
        {
            var normal=Normalize(Cross(b-a,d-a));
            if(Dot(normal,face)<0){(b,d)=(d,b);normal=-normal;}
            Face(material,a,b,c,d,normal,normal);
        }
        for(int i=0;i<n;i++)
        {
            var p=Point(i,true);
            var q=Point(i+1,true);
            Quad(Point(i,false),Point(i+1,false),q,p,outward,edge);
            if(i%2==1 && i+2<n)Quad(Point(0,true),p,q,Point(i+2,true),outward,finish);
        }
    }
    void Fastener(int side,float x,float y,float z,float radius,bool gold=false)
    {
        var axle=Quaternion.CreateFromAxisAngle(UnitY,side*MathF.PI*.5f);
        var p=new Vector3(side*x,y,z);
        Revolve(p,axle,12,(-1.3f,radius,0),(.3f,radius,2),(1.6f,radius*.83f,gold?3:7),
                 (1.72f,radius*.38f,gold?3:0),(1.07f,radius*.31f,2),(1.05f,.07f,2));
        Panel(p+new Vector3(side*1.79f,0,0),new(.22f,.16f*radius,1.16f*radius),
              Quaternion.CreateFromAxisAngle(UnitX,.35f+z*.016f),2);
    }
}
