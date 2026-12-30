using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

internal sealed partial class Eruption
{
    // A ground clod has no collider. Sample terrain to hide it on contact,
    // including in a rising berm. No hit, destruction or visibility callback.
    void Ballistic()
    {
        int total=budget==3?179:budget==2?132:93;
        Vector3 x=field.Lateral,z=field.Forward;
        for(int i=0;i<total;i++)
        {
            bool trench=i%5==0;
            float along=trench?2+(field.Length-2)*Random(i,127):field.Length+Signed(i,26)*6;
            float across=Signed(i,25)*(trench?3.6f:8.6f);
            float start=trench ? .029f+along/758:RailWitness.BreakTime-.032f+.186f*Random(i,221);
            float age=t-start;
            if(age<0||age>7.87f)continue;
            var origin=field.Point(along,across);
            origin.Y=Prior(origin);
            float size=.083f+Pow(Random(i,108),3)*(trench ? .52f:1.18f);
            if(origin.Y<-48||size<.26f&&budget==1)continue;
            float height=(trench?8:12)+Random(i,317)*(trench?14:29.34f);
            float advance=(trench?18:12.6f)+17.4f*Random(i,41)+height*.24f;
            float span=Signed(i,89)*(trench?7:21)+.72f*across;
            float friction=.301f+.88f/(1+size*3.1f);
            float progress=Drag(age,friction);
            float y=height*age-5.62f*age*age;
            var p=origin+(x*span+z*advance)*progress+UnitY*y;
            float floor=Ground(p);
            if(p.Y+size<floor||p.Y<Max(-49,origin.Y-23)||age*11.24f>height&&p.Y+size<Late(p))continue;
            if(!InFront(p,size*2))continue;
            float fade=Smooth(7.83f,6.63f,age);
            var axis=Norm(new Vector3(Signed(i,33),Signed(i,52),Signed(i,71)),UnitX);
            float spin=Tau*Random(i,136)+(4.31f+8.41f*Random(i,7))*age/(1+.91f*size);
            var rotation=Quaternion.CreateFromAxisAngle(axis,spin);
            Rock(p,rotation,size*fade,i);
            if(age<.57f&&i%3==0)
            {
                var v=(x*span+z*advance)*Exp(-age*friction)+UnitY*(height-11.24f*age);
                Rod(p-v*.027f,p,Min(.087f,size*.44f),Smooth(.54f,.035f,age),age<.21f?7:9);
            }
        }
    }
    void Rock(Vector3 p,Quaternion rotation,float size,int key)
    {
        if(size<.012f||!dirt.Space(24))return;
        Vector3 a=Transform(UnitX,rotation)*size,b=Transform(UnitY,rotation)*(size*(.26f+.47f*Random(key,127))),
                c=Transform(UnitZ,rotation)*(size*(.49f+.61f*Random(key,135)));
        Span<Vector3> points=stackalloc Vector3[8];
        for(int i=0;i<8;i++)
        {
            var v=((i&1)==0?-a:a)+((i&2)==0?-b:b)+((i&4)==0?-c:c);
            points[i]=p+v*(.61f+.37f*Random(i,key+3));
        }
        Plane(points,0,1,5,4,key+6);
        Plane(points,2,6,7,3,key+7);
        Plane(points,2,3,1,0,key+8);
        Plane(points,4,5,7,6,key+9);
        Plane(points,0,4,6,2,key+10);
        Plane(points,1,3,7,5,key+11);
    }
    void Plane(ReadOnlySpan<Vector3> p,int a,int b,int c,int d,int k)
    {
        Vector3 n=Norm(Cross(p[b]-p[a],p[d]-p[a]),UnitY);
        float start=.71f*Random(k,47),shade=Random(k,13);
        float q=.29f+.41f*shade;
        int first=dirt.Count;
        dirt.Add(p[a],n,Pigment(start,q));
        dirt.Add(p[b],n,Pigment(start+.27f,q-.088f));
        dirt.Add(p[c],n,Pigment(start+.24f,q-.234f));
        dirt.Add(p[d],n,Pigment(start+.03f,q-.12f));
        dirt.Quad(first,first+1,first+2,first+3);
    }
}
