using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class Furniture
{
    // Elliptical high spots catch a moving light across the sculpted badge.
    // The supporting flat relief stays visible along the edges and in shadow.
    void HighSpot(Vector3 origin,int side,float angle,float length,float width,float depth,int finish,int facets=12)
    {
        var outward=side*UnitX;
        var longAxis=UnitZ*MathF.Cos(angle)+UnitY*MathF.Sin(angle);
        var cross=Cross(outward,longAxis);
        Vector3 RingPoint(int j,float at)
        {
            float t=j*(2*MathF.PI/facets);
            var radial=longAxis*(length*MathF.Cos(t))+cross*(width*MathF.Sin(t));
            return origin+outward*(depth*MathF.Sin(at))+radial*MathF.Cos(at);
        }
        Vector3 Normal(int j,float at)
        {
            float t=j*(2*MathF.PI/facets);
            var radial=longAxis*(MathF.Cos(t)/length)+cross*(MathF.Sin(t)/width);
            return Normalize(outward*(MathF.Sin(at)/depth)+radial*MathF.Cos(at));
        }
        for(int k=0;k<4;k++)
        {
            float a=k*.3915f,b=a+.3915f;
            for(int i=0;i<facets;i++)
            {
                int slot=Points.Count;
                Face(finish,RingPoint(i,a),RingPoint(i+1,a),RingPoint(i+1,b),RingPoint(i,b),
                    Normal(i,a),Normal(i+1,a));
                Points[slot+2]=new(Points[slot+2].Position,Normal(i+1,b));
                Points[slot+3]=new(Points[slot+3].Position,Normal(i,b));
            }
        }
    }

    // One raised relief on each side of the fore-end. All recesses, eye
    // sockets and wing vanes retain depth at the oblique first-person angle.
    void Mark(int side,float x,float y,float z,float scale,bool winged)
    {
        void Carve(float a,float b,int surface,int rim,params (float z,float y)[] line)
        {
            for(int i=0;i<line.Length;i++)line[i]=(z+line[i].z*scale,y+line[i].y*scale);
            Relief(side,x+scale*a,x+scale*b,surface,rim,line);
        }
        void Emboss(float a,float b,float h,float rz,float ry,float rx,float incline,int coat=3)
        {
            var centre=new Vector3(side*(x+h*scale),y+b*scale,z+a*scale);
            HighSpot(centre,side,incline,rz*scale,ry*scale,rx*scale,coat);
        }
        if(winged)
        foreach(int sign in new[]{-1,1})
        {
            Carve(-1,1.6f,0,2,(sign*10,6),(sign*23,24),(sign*72,29),
                (sign*58,0),(sign*30,-22),(sign*12,-19));
            for(int j=0;j<7;j++)
            {
                float root=13+j*.72f,low=12.7f-j*5.27f;
                float tip=75-6.1f*j,high=32-7.65f*j;
                Carve(1.3f,2.6f,3,0,(sign*root,low+2),(sign*(root+6),low+5),
                      (sign*tip,high),(sign*(tip-3),high-7),(sign*(root+5),low-4),(sign*root,low-4));
                float length=MathF.Sqrt((tip-root)*(tip-root)+(high-low)*(high-low));
                Emboss(sign*(root+tip)*.5f,(low+high)*.5f-1.3f,2.55f,
                    length*.49f,2.96f,2.12f,sign*MathF.Atan2(high-low,tip-root));
            }
            Emboss(21*sign,6,2.2f,17,7.3f,3.1f,.8f*sign);
            Emboss(22*sign,-6,2.2f,12,6.3f,2.7f,.43f*sign);
            Emboss(19*sign,10,4,7,5,2.8f,.68f*sign);
        }
        // Form the vault, jaw, cheekbones, dark sockets and individual teeth.
        Carve(-1,3,3,0,(-13,-9),(-16,3),(-13,15),(-6,20),(6,20),(13,15),(16,3),(13,-9),(7,-12),(-7,-12));
        Emboss(0,7.6f,2.42f,15.5f,14.2f,6.25f,0);
        Emboss(0,-8,2.2f,10.3f,7,4.2f,0);
        Carve(2.9f,5.8f,2,0,(-9,-16.5f),(9,-16.5f),(9,-10),(-9,-10));
        for(int i=-2;i<=2;i++)Emboss(3.37f*i,-14.7f,5.72f,3.95f,1.56f,1.65f,1.57f);
        foreach(int sign in new[]{-1,1})
        {
            Emboss(10.92f*sign,-5.84f,3.3f,5.8f,3.2f,2.5f,.56f*sign);
            Emboss(7.24f*sign,-.28f,4.5f,5.58f,5.7f,3.34f,.34f*sign,2);
            Emboss(7.62f*sign,4.86f,6,6.36f,2.22f,2.6f,.34f*sign);
            Emboss(1.24f*sign,-8,6.2f,3.1f,1.23f,1.4f,.36f*sign-1.57f,2);
        }
    }
}
