using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class Furniture
{
    public Furniture(Hull hull,bool protectedSight):this(Weapon.Vehicle)
    {
        if(protectedSight) SightBox();
        else PassengerStep(hull);
        if(Points.Count>=64000) throw new InvalidOperationException("Attachment vertex limit");
    }

    void PassengerStep(Hull hull)
    {
        var flat=Quaternion.Identity;
        var alongX=Quaternion.CreateFromAxisAngle(UnitY,MathF.PI*.5f);
        var up=Quaternion.CreateFromAxisAngle(UnitX,-MathF.PI*.5f);
        // Origin at step, not hull origin. Mount through the nonmoving side plate, clear of the wheel run.
        float recess=hull.BraceLength*1000;
        Panel(new(-193,-63,0),new(940,74,786),flat,0);
        for(int i=0;i<13;i++) Panel(new(-50,-17,-348+58*i),new(634,34,43),flat,1);
        Panel(new(272,5,0),new(19,85,802),flat,2);
        foreach(int sign in new[]{-1,1})
        {
            Panel(new(-331,-51,sign*359),new(1190,85,81),flat,0);
            Panel(new(-353,596,sign*354),new(63,1170,72),flat,0);
            Panel(new(-457,915,sign*354),new(281,132,101),flat,5);
            var bolt=new Vector3(-341,925,sign*354);
            Revolve(bolt,alongX,8,(-28,32,0),(38,32,1),(43,24,1),(43,.5f,0));
        }
        var handle=Carry.Grip*1000;
        Revolve(handle,up,20,(-266,21,0),(-132,21,1),(-124,18,0),(-114,18,3),
            (-109,19,2),(100,19,2),(108,18,3),(120,18,3),(131,21,0),(264,21,1));
        for(int i=0;i<10;i++) Ring(handle,up,-92+20*i,21.2f,6,0,16);
        foreach(var y in new[]{-241f,246})
        {
            var pin=handle+UnitY*y;
            Revolve(pin,alongX,16,(-recess,31,0),(-48,31,0),(-44,29,3),(-27,29,3),
                (-24,34,1),(18,34,0),(26,27,1),(26,.5f,0));
            Panel(pin-UnitX*(recess*.65f),new(recess*.7f,128,100),flat,5);
        }
    }

    void SightBox()
    {
        // A steel periscope housing around the live view. The open centre uses the game's own camera.
        var axis=Quaternion.Identity;
        for(int s=-1;s<=1;s+=2)
        {
            Panel(new(0,s*368,491),new(2100,280,234),axis,0);
            Panel(new(0,s*241,388),new(1760,41,63),axis,2);
            Panel(new(0,s*220,407),new(1490,8,32),axis,1);
            Panel(new(0,s*383,161),new(2250,161,525),axis,2);
            Panel(new(s*825,0,370),new(320,1130,500),axis,2);
            Panel(new(s*665,0,405),new(40,473,50),axis,0);
            Panel(new(s*652,0,403),new(21,401,29),axis,1);
            for(int k=0;k<=8;k++)
            {
                var cap=new Vector3(-557+139*k,s*263,371);
                Revolve(cap,axis,8,(-20,1,2),(-20,12,0),(-16,16,1),(14,16,0));
            }
            // Viewer adjustment wheels and padded brow.
            var wheel=new Vector3(s*483,-235,323);
            Revolve(wheel,axis,40,(-28,.15f,0),(-28,15,3),(-27,31,0),(-34,37,1),
                (-35,58,2),(-31,64,1),(-20,64,0),(-18,59,3),(30,59,0),(31,43,0));
            for(int j=0;j<24;j++)
            {
                Quaternion q=Quaternion.CreateFromAxisAngle(UnitZ,j*MathF.PI/12);
                Panel(wheel+Transform(new Vector3(52,0,-34),q),new(j%3==0?17:9,3,3),q,j%3==0?3:1);
            }
            Panel(new(s*245,258,343),new(420,61,64),axis,2);
            Panel(new(s*183,253,308),new(48,23,8),axis,0);
            Panel(new(s*183,253,302),new(39,13,5),axis,5);
        }
        for(int j=0;j<25;j++)
        {
            var basePoint=new Vector3(-283+j*23.5f,-230,352);
            Panel(basePoint,new(4,j%4==0?24:12,13),axis,j%4==0?3:1);
        }
        Panel(new(0,-278,350),new(275,40,54),axis,0);
        Panel(new(0,-272,318),new(161,22,16),axis,2);
        for(int k=-4;k<=4;k++)
            Panel(new(k*17,-272,309),new(11,12,6),axis,0);
        Dashboard();
    }
}
