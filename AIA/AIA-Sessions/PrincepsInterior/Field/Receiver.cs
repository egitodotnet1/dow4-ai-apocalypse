using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class Furniture
{
    // A removable sleeve. Fit the existing receiver and the rear of the sight in
    // the muzzle's frame, without allowing any part into the iron sight picture.
    public static Furniture Receiver(Bolt fit)
    {
        var plate=new Furniture(Weapon.Bolter);
        var flat=Quaternion.Identity;
        var rear=Quaternion.CreateFromAxisAngle(UnitY,MathF.PI);
        float back=Math.Clamp(fit.Low.Z*1000,-177,-53);
        float upper=fit.Height*1000;
        float seat=Math.Clamp(upper-197,157,249);
        float half=Math.Max(Math.Clamp(1000*Math.Max(-fit.Low.X,fit.High.X),56,81),
                            Math.Clamp(1000*fit.StockWidth+8,56,99));
        float height=Math.Max(seat-22,Math.Min(upper-115,fit.StockTop*1000+10));
        seat=Math.Max(seat,Math.Min(upper-114,height+3));
        // Stepped shoulder stock. The two lower cut-outs let the firing hand move.
        var contour=Crown(back-10,half-19,height-13,67,13);
        void Rise(float z,float w,float h,float y,int a,int b,int c)
        {
            var next=Crown(z,w,h,y,Math.Min(14,(h-y)*.3f));
            plate.Laminate(contour,next,a,b,c);
            contour=next;
        }
        Rise(back-7,half-12,height-8,63,2,2,2);
        Rise(back-1,half-8,height-4,55,0,0,0);
        Rise(back+1,half-6,height,54,1,1,1);
        Rise(back+5,half-4,height,53,2,2,0);
        Rise(back+12,half-4,height,53,0,0,0);
        Rise(back+14,half-2,height+1,53,1,1,1);
        Rise(back+21,half,height+2,50,2,0,0);
        Rise(back+24,half,height+3,50,1,1,1);
        Rise(back+29,half,height+3,50,3,2,0);
        Rise(back+32,half,height+2,50,1,1,1);
        Rise(28,half+2,seat,46,0,0,2);
        Rise(35,half+3,seat+3,40,0,1,1);
        Rise(43,half+3,seat+3,40,0,2,2);
        Rise(46,half+2,seat,44,0,1,1);
        Rise(68,half-12,seat-15,66,2,2,0);
        // Rear closure and a shallow relief with a pair of captive pins.
        float mid=(height+54)/2;
        plate.Panel(new(0,mid,back+6),new(2*(half-22),height-72,33),flat,2);
        plate.Panel(new(0,mid,back-11),new(2*(half-28),height-92,8),flat,0);
        for(int j=0;j<6;j++)
            plate.Panel(new(0,mid+(j-2.5f)*(height-97)*.137f,back-15),new(half-17,3,3),flat,2);
        foreach(int side in new[]{-1,1})
        {
            var across=Quaternion.CreateFromAxisAngle(UnitY,side*MathF.PI*.5f);
            var fastener=new Vector3(side*(half-31),mid,back-16);
            plate.Revolve(fastener,rear,20,(-6,8,0),(0,8,1),(1.4f,7,1),(1.8f,6,2),(2,1,2));
            plate.Revolve(fastener,rear,6,(1,5,2),(2.4f,5,3),(3,4,1),(3,.3f,0));
            // Two-piece rail with a thumb recess. Pins recessed into the smoked steel.
            plate.Panel(new(side*(half-1),seat-38,190),new(15,53,269),flat,2);
            plate.Panel(new(side*(half+6),seat-35,190),new(7,32,254),flat,0);
            plate.Panel(new(side*(half+9),seat-22,190),new(3,2.7f,248),flat,1);
            for(int j=0;j<8;j++)
                plate.Panel(new(side*(half+10),seat-36,97+26*j),new(3,14,11),
                      Quaternion.CreateFromAxisAngle(UnitX,-.2f),2);
            foreach(float z in new[]{74f,304f})
            {
                var pin=new Vector3(side*(half+9),seat-35,z);
                plate.Revolve(pin,across,16,(-3,9,2),(1,9,0),(2,8,1),(2.7f,6,2),(2.7f,.1f,2));
                plate.Revolve(pin,across,6,(2.4f,5,0),(3.6f,5,1),(4,4,0),(4,.3f,0));
            }
            // Broad vents on the gripping face.
            plate.Panel(new(side*69,154,659),new(14,91,181),flat,0);
            for(int j=0;j<6;j++)
            {
                var tilt=Quaternion.CreateFromAxisAngle(UnitX,.34f);
                plate.Panel(new(side*76,154,597+25*j),new(3,63,13),tilt,2);
                plate.Panel(new(side*77,151,591+25*j),new(2,59,2),tilt,1);
            }
        }
        // A ribbed pad, centred below the rear lens. No surface crosses the sight.
        var pad=new Vector3(0,height+1,back+(32-back)*.5f);
        float length=Math.Max(25,-back-28);
        plate.Panel(pad,new(2*(half-19),8,length+7),flat,0);
        plate.Panel(pad+UnitY*3,new(2*(half-22),6,length+4),flat,2);
        for(int j=-3;j<=3;j++)
            plate.Panel(pad+new Vector3(0,6,j*length*.123f),new(2*(half-30),2.75f,Math.Min(6,length*.08f)),flat,0);
        if(upper>350)
        {
            // Recessed glass with a knurled range collar and a hood below the raised post.
            float z=Math.Clamp(fit.Ocular*1000-8,back-12,129);
            var middle=new Vector3(0,upper-92,z);
            plate.Revolve(middle,flat,40,
              (-7,.2f,4),(-7,12,4),(-5,24,4),(-2,36,4),(-1,45,4),(-2,47,3),
              (-3,48,1),(-15,48,2),(-19,50,0),(-20,54,0),(-17,57,1),(-4,57,2),
              (1,60,0),(9,60,0),(11,62,1),(38,62,0),(40,60,1),(85,59,0),
              (89,61,1),(108,61,2),(111,56,0),(210,55,0),(213,49,1),(213,2,2));
            plate.Ring(middle,flat,5,61,5,3);
            plate.Graduation(middle,flat,25,62.38f,52,4,2.8f,21);
            plate.Ring(middle,flat,49,61,6,2);
            plate.Ring(middle,flat,99,63,9,0);
            plate.Panel(new(0,(seat+upper-128)*.5f,165),new(63,Math.Max(27,upper-seat-114),165),flat,2);
            var wheel=middle+new Vector3(-51,-5,125);
            var axis=Quaternion.CreateFromAxisAngle(UnitY,-MathF.PI*.5f);
            plate.Revolve(wheel,axis,28,(-12,31,0),(6,31,0),(8,28,1),(17,28,2),(18,30,1),(25,30,0),
                (27,29,1),(27,23,0),(26,22,2),(26,8,2),(28,7,3),(28,.1f,3));
            plate.Graduation(wheel,axis,13,28.4f,28,4,2.6f,9);
        }
        var grip=new Vector3(0,26,Math.Clamp(fit.Left.Z*1000,535,748));
        plate.Panel(grip+UnitY*37,new(128,100,193),flat,0);
        for(int j=-4;j<=4;j++)plate.Panel(grip+new Vector3(0,-14,j*20),new(132,14,11),flat,2);
        return plate;
    }
}
