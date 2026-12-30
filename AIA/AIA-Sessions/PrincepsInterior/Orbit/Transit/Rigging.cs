using System;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// Vented round assault canopy. A gore is sewn to each side of the load tape.
// Y starts at the rider's shoulder harness. Each cord terminates at a skirt seam.
internal sealed class Rigging
{
    internal const int Gores=24,Across=5,Rows=12;
    const int Red=27,Harness=29,Cloth=28,Trim=34;
    internal readonly List<Vector3> Points=new();
    internal readonly List<Vector3> Normals=new();
    internal readonly List<Vector2> Coordinates=new();
    internal readonly List<int> Indices=new();
    internal int Lines;
    const float Tau=2*PI;

    internal static Vector3 Dome(int panel,float along,float across)
    {
        float a=Tau*(panel+across)/Gores;
        float arc=.083f+along*1.459f;
        float swelling=.102f*Sin(PI*across)*Sin(arc);
        float radius=(3.66f+swelling)*Sin(arc);
        float y=4.72f+(2.29f+swelling)*Cos(arc)+.065f*Sin(PI*across)*along*along;
        return new Vector3(radius*Cos(a),y,radius*Sin(a));
    }

    void Vertex(Vector3 point,Vector3 normal,int tile,float u,float v)
    {
        Points.Add(point);
        Normals.Add(normal);
        Coordinates.Add(new((tile%8+.089f+u*.822f)/8,(tile/8+.089f+v*.822f)/8));
    }

    void Pair(int a,int b,int c,int d)
    {
        Indices.Add(a);Indices.Add(b);Indices.Add(c);
        Indices.Add(b);Indices.Add(d);Indices.Add(c);
    }

    void Line(Vector3 a,Vector3 z,float width,int tile,int n=4)
    {
        int root=Points.Count;
        var dir=Normalize(z-a);
        var x=Normalize(Cross(dir,Abs(dir.Y)>.86f?UnitX:UnitY));
        var y=Cross(x,dir);
        for(int i=0;i<=n;i++)
        {
            float f=i/(float)n;
            var side=x*Cos(Tau*f)+y*Sin(Tau*f);
            var rim=side*width;
            Vertex(a+rim,side,tile,f,0);
            Vertex(z+rim,side,tile,f,1);
            if(i>0)Pair(root+2*i-2,root+2*i-1,root+2*i,root+2*i+1);
        }
    }

    internal Rigging()
    {
        for(int g=0;g<Gores;g++)
        {
            int next=(g+1)%Gores;
            int start=Points.Count;
            for(int row=0;row<=Rows;row++)
            {
                float t=row/(float)Rows;
                for(int col=0;col<=Across;col++)
                {
                    float v=col/(float)Across;
                    var p=Dome(g,t,v);
                    var tangent=Dome(g,t+.001f,v)-Dome(g,t-.001f,v);
                    var across=Dome(g,t,v+.001f)-Dome(g,t,v-.001f);
                    var normal=Normalize(Cross(across,tangent));
                    Vertex(p,normal,(g+1)%12<=1?Red:Cloth,v,t);
                    if(row>0&&col>0)
                    {
                        int k=start+row*(Across+1)+col;
                        Pair(k-Across-2,k-Across-1,k-1,k);
                    }
                }
            }
            // Keep the grid contiguous. End caps, tape and cord vertices must come
            // after the final cloth row or their indices cut holes in the canopy.
            int inner=Points.Count;
            for(int i=start;i<inner;i++)
            {
                Points.Add(Points[i]-.004f*Normalize(Points[i]-UnitY*4.72f));
                Normals.Add(-Normals[i]);
                Coordinates.Add(Coordinates[i]);
            }
            for(int r=1;r<=Rows;r++)
            for(int c=1;c<=Across;c++)
            {
                int k=inner+r*(Across+1)+c;
                Pair(k-Across-2,k-1,k-Across-1,k);
            }
            for(int r=1;r<=Rows;r++)
                Line(Dome(g,(r-1f)/Rows,0),Dome(g,r/(float)Rows,0),.016f,Harness);
            Line(Dome(g,0,0),Dome(next,0,0),.023f,Trim);
            for(int col=0;col<Across;col++)
                Line(Dome(g,1,col/(float)Across),Dome(g,1,(col+1)/(float)Across),.013f,Harness);
            Vector3 skirt=Dome(g,1,0);
            float side=skirt.X>=0?1:-1;
            var riser=new Vector3(.365f*side,.605f,skirt.Z>=0?.102f:-.184f);
            Line(riser,skirt,.0065f,Harness);
            Lines++;
        }
        for(int i=-1;i<=1;i+=2)
        for(int k=0;k<2;k++)
        {
            var buckle=new Vector3(i*.211f,-.06f,-.024f);
            Line(buckle,new Vector3(i*.365f,.605f,k==0?.102f:-.184f),.018f,Harness);
        }
    }
}
