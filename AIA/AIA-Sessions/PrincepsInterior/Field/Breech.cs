using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class Furniture
{
    // Sleeves around the crew's existing charge regulators. Keep the original receiver and its paint.
    // Dimensions use the same millimetre frame as the iron sights.
    void Breech(bool plasma)
    {
        var level=Quaternion.Identity;
        var aft=Quaternion.CreateFromAxisAngle(UnitY,MathF.PI);
        var port=Quaternion.CreateFromAxisAngle(UnitY,-MathF.PI*.5f);
        var up=Quaternion.CreateFromAxisAngle(UnitX,-MathF.PI*.5f);
        float x=plasma?-4:-6,y=plasma?175:145,z=plasma?8:-18;
        Vector3 hub=new(x,y,z);
        int cheeks=plasma?5:0;
        if(!plasma) Palette[5]=new("Olive enamel",58,68,52,.32f,.37f);
        // Machined cap with two different stops, a captive brass washer and a slotted centre.
        Revolve(hub,aft,24,(-35,17,0),(-29,22,0),(-21,22,1),(-20,22.8f,1),
              (-10,22.8f,0),(-9,21.5f,1),(-9,20,0),(-7,20,2),(-6,21,2),
              (-1,21,0),(1,19.6f,1),(1,17,2),(1.5f,16.6f,3),(1.5f,14,3),
              (1,13.6f,2),(1,12,0),(2.3f,10.8f,1),(2.3f,.12f,0));
        for(int i=0;i<12;i++)
        {
            var angle=Quaternion.CreateFromAxisAngle(UnitZ,i*MathF.PI/6);
            Panel(hub+Transform(new Vector3(18.2f,0,-1.17f),angle),new(2.1f,i%3==0?2.6f:.97f,.55f),
                  angle,i%3==0?3:1);
        }
        Panel(hub-UnitZ*2.47f,new(13,2.36f,.57f),Quaternion.CreateFromAxisAngle(UnitZ,.29f),2);
        if(plasma)
        {
            Panel(new(-4,179,66),new(62,15,41),level,cheeks);
            for(int j=0;j<6;j++)
            {
                Panel(new(-4,191,66+j*13),new(57-j*1.5f,6,8),level,2);
                Panel(new(-4,194,66+j*13),new(48-j*1.5f,1.65f,4),level,4);
            }
            return;
        }
        // Recessed latch at the back of the upper receiver. The top stays below the notch.
        Panel(new(-7,176,62),new(60,9,65),level,5);
        Panel(new(-7,179,59),new(43,5,59),level,2);
        Panel(new(-7,181.6f,60),new(22,2,51),level,0);
        for(int j=0;j<7;j++)
            Panel(new(-7,182.66f,42+j*6),new(20,1.3f,2.2f),level,j==0?3:1);
        foreach(int sign in new[]{-1,1})
        {
            float side=-7+sign*26;
            Panel(new(side,181.2f,59),new(5,2.2f,54),level,0);
            Panel(new(side,182.4f,61),new(2,1.1f,49),level,1);
            foreach(float seat in new[]{40,81})
                Revolve(new(side,181,seat),up,8,(0,3.6f,0),(2.1f,3.1f,1),(2.16f,1.62f,0),(2.18f,.1f,2));
        }
        // Short lever on the visible side and a ribbed stock collar.
        var latch=new Vector3(-47,138,108);
        Panel(latch,new(5,24,69),level,5);
        Revolve(latch+UnitZ*21,port,12,(-4,10,2),(5,10,0),(6,8,1),(7,7,0),(7,.1f,2));
        for(int j=0;j<4;j++)
            Panel(latch-UnitX*3.1f+UnitZ*(j*7-26),new(2.8f,17,3.5f),
                Quaternion.CreateFromAxisAngle(UnitX,-.47f),1);
        Panel(new(-5,116,-49),new(55,11,43),level,2);
        for(int i=0;i<4;i++) Panel(new(-5,121,-64+i*9),new(50,3,5),level,0);
    }
}
