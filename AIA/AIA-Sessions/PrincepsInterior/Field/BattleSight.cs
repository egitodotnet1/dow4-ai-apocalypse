using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class Furniture
{
    public static readonly Vector3 BraceWrist=new(-.076f,-.118f,-.068f);

    // A hand under the forestock. Each finger follows a distinct bend around the forward grip.
    public static Furniture Brace()
    {
        var part=new Furniture(Weapon.Bolter);
        part.Palette[4]=new("Vermilion glove",113,20,15,.4f,.44f);
        var level=Quaternion.Identity;
        void Span(Vector3 a,Vector3 b,float radius,int index)
        {
            var d=b-a;
            var q=Quaternion.CreateFromYawPitchRoll(MathF.Atan2(d.X,d.Z),-MathF.Asin(d.Y/d.Length()),0);
            float n=d.Length();
            part.Revolve(a,q,12,(-6,.21f,2),(-4,radius*.79f,2),(3,radius,index),
                                 (n-2,radius,index),(n+4,radius*.77f,1),(n+5,.23f,2));
        }
        Span(BraceWrist*1000,new(-50,-61,24),62,2);
        Span(new(-100,-98,-68),new(-99,-35,50),31,4);
        part.Panel(new(-111,-55,-3),new(24,85,145),Quaternion.CreateFromAxisAngle(UnitX,-.236f),4);
        part.Revolve(new(-109,-56,-3),Quaternion.CreateFromAxisAngle(UnitY,-1.571f),20,
                      (9,27,0),(17,25,3),(18,19,1),(18.3f,1,4));
        for(int j=0;j<4;j++)
        {
            float z=58-38*j,r=20.5f-.6f*j;
            var left=new Vector3(-60,-54,z);
            var baseJoint=new Vector3(14,-81+Math.Abs(j-1)*3,z);
            var joint=new Vector3(65,-41,z);
            Span(left,baseJoint,r,4);
            Span(baseJoint,joint,r,2);
            Span(joint,new Vector3(67,22-j*6,z+5),r-.7f,4);
            part.Revolve(baseJoint,level,12,(-16,13,2),(-13,22,1),(10,22,4),(13,17,0),(15,.3f,2));
        }
        Span(new(-85,-61,18),new(-88,2,-45),26,4);
        Span(new(-88,2,-45),new(-77,48,-2),25,0);
        return part;
    }

    public static Furniture BattleSight(float height)
    {
        var kit=new Furniture(Weapon.Bolter);
        float y=height*1000;
        var flat=Quaternion.Identity;
        var rear=Quaternion.CreateFromAxisAngle(UnitY,MathF.PI);
        var across=Quaternion.CreateFromAxisAngle(UnitY,-MathF.PI*.5f);
        float drop=y-207;
        kit.Panel(new(0,207+drop*.5f-18,148),new(79,Math.Max(16,drop-14),64),flat,0);
        kit.Panel(new(0,y-26,148),new(85,8,59),flat,1);
        kit.Panel(new(0,y-18,148),new(81,8,52),flat,2);
        // A closed, highlighted base and an open rear notch above the highest visible part.
        foreach(int side in new[]{-1,1})
        {
            float x=side*22;
            kit.Panel(new(x,y-11,136),new(18,24,29),flat,0);
            kit.Panel(new(x,y+1,136),new(17,2,27),flat,1);
            kit.Revolve(new(x,y-7,122),rear,20,(0,6,0),(2,6,2),(2.7f,4.8f,3),(2.8f,.13f,3));
            kit.Panel(new(side*33,y-48,112),new(9,37,7),flat,2);
            for(int j=0;j<4;j++)
                kit.Panel(new(side*33,y-36-j*7,108),new(6,1.8f,1.5f),flat,j==0?3:1);
        }
        kit.Revolve(new(-39,y-46,148),across,24,(0,19,0),(4,19,1),(6,16,2),(14,16,0),(15,12,1),(15,.2f,2));
        kit.Graduation(new(-39,y-46,148),across,10,16.1f,26,4,1.9f,8);
        kit.Panel(new(0,202+drop*.5f,808),new(23,drop-12,29),flat,0);
        kit.Panel(new(0,y-13,808),new(11,18,16),flat,2);
        kit.Panel(new(0,y-8,808),new(9,9,18),flat,3);
        return kit;
    }
}
