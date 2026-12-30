using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

internal static class ShoulderGrip
{
    // Wrist, not palm centre. The metacarpals carry the front of the stock
    // while the fingers close around the right side. Use the same approach
    // and exit for an empty and a partly full magazine.
    internal static Vector3 Fore(Weapon gun)=>new(-.074f,gun==Weapon.Plasma?-.049f:-.011f,.205f);
    internal static readonly Quaternion Cradle=Quaternion.CreateFromYawPitchRoll(-.653f,-.017f,1.55f);
    internal static readonly Quaternion Pocket=Quaternion.CreateFromYawPitchRoll(-.31f,.034f,1.51f);
    internal static readonly Vector3 CradlePoint=new(-.076f,-.021f,.218f);
    internal static readonly Quaternion Guard=Quaternion.CreateFromYawPitchRoll(-.215f,-.01f,1.54f);
    internal static readonly Quaternion Lever=Quaternion.CreateFromYawPitchRoll(.4f,-1.416f,0);
    internal static readonly Quaternion BoxSide=Quaternion.CreateFromYawPitchRoll(0,-MathF.PI*.5f,0);
    internal static Vector3 Reach(Vector3 rest,Vector3 contact,float fraction)
    {
        float arc=4*fraction*(1-fraction);
        return Lerp(rest,contact,fraction)+new Vector3(-.049f,-.023f,.005f)*arc;
    }
}

// Dimensions in metres relative to the Vindicare trigger. The well spans z 36–174 mm.
public readonly record struct Exchange(Link Magazine,Link Handle,Vector3 Left,float Attend,float Pull,float Raise)
{
    static float Curve(float t,float a,float b)
    {
        var f=Math.Clamp((t-a)/(b-a),0,1);
        return f*f*(3-2*f);
    }
    static float Window(float t,float a,float b,float c,float d)=>Curve(t,a,b)*(1-Curve(t,c,d));

    public static Exchange Pose(float t,float recoil)
    {
        float outOfWell=Window(t,.179f,.33f,.526f,.67f);
        float waist=Window(t,.31f,.446f,.481f,.594f);
        float press=Window(t,.661f,ReloadPlan.For(Weapon.Sniper).Seat.At,.692f,.726f);
        float withdraw=.193f*outOfWell+.032f*waist-.009f*press;
        var drop=new Vector3(-.095f*waist,.043f-withdraw,.105f-.066f*waist);
        var box=new Link(drop,Quaternion.CreateFromYawPitchRoll(.38f*waist,-.87f*waist,-.336f*waist));
        float draw=Window(t,.770f,.841f,.848f,.913f);
        var bolt=new Link(new Vector3(-.053f,.069f,.063f-.115f*draw-.066f*recoil),Quaternion.Identity);
        float toWell=Window(t,.014f,.173f,.691f,.791f);
        float toBolt=Window(t,.691f,.791f,.902f,1);
        // The hand travels straight from the seated box to the bolt. A short
        // lateral arc clears the knuckles without a detour through the foregrip.
        var boxHand=box.Apply(new Vector3(-.0627f,-.043f,-.068f));
        var boltHand=bolt.Apply(new Vector3(-.102f,.003f,-.082f));
        float transfer=Curve(t,.691f,.791f);
        float engaged=Math.Min(1,toWell+toBolt);
        var hand=ShoulderGrip.Reach(ShoulderGrip.CradlePoint,Lerp(boxHand,boltHand,transfer),engaged);
        hand.X-=.034f*4*transfer*(1-transfer);
        return new(box,bolt,hand,toWell,toBolt,Window(t,0,.203f,.812f,1));
    }
}

public sealed partial class Runner
{
    public Exchange ActionParts=>Exchange.Pose(ServicePose,
        Gun==Weapon.Sniper?MathF.Sin(MathF.PI*Math.Clamp((.58f-delay-.136f)/.163f,0,1)):0);
}

public sealed partial class Furniture
{
    public static Furniture Magazine()
    {
        var box=new Furniture(Weapon.Native);
        // The upper lip disappears into the feed sleeve. Three deep, long
        // flutes identify this compact box in profile and during the change.
        var flat=Quaternion.Identity;
        box.Housing(0,0,1,(-65,30,-70,20,7),(-59,36,-74,23,8),
            (59,36,-74,23,8),(65,30,-70,20,7));
        box.Panel(new(0,-74,0),new(65,4,114),flat,2);
        box.Panel(new(0,-77.6f,0),new(59,5,97),flat,3);
        foreach(int side in new[]{-1,1})
        {
            for(int i=-1;i<=1;i++)
            {
                float z=i*37;
                box.Relief(side,35.6f,38,2,1,(z-8,-55),(z-4,-61),(z+4,-61),(z+8,-55),
                    (z+8,-14),(z+4,-8),(z-4,-8),(z-8,-14));
            }
            box.Panel(new(37*side,9,0),new(4,6,110),flat,1);
        }
        for(int i=-2;i<=2;i++)
            box.Revolve(new(0,22,i*19),flat,16,(-8,.5f,0),(-7,6.8f,0),(-3,7.5f,3),(6,7.5f,3),(8,4,1),(9,1,1));
        return box;
    }
    public static Furniture ChargingHandle()
    {
        var slide=new Furniture(Weapon.Native);
        var left=Quaternion.CreateFromAxisAngle(UnitY,-MathF.PI*.5f);
        slide.Panel(new(3,0,0),new(10,10,57),Quaternion.Identity,2);
        slide.Revolve(Zero,left,24,(-6,.1f,0),(-5,9,0),(8,9,1),(9,6,0),(21,6,0),(22,10,3),
            (36,10,0),(38,8,1),(39,6,2),(39,.1f,0));
        for(int i=0;i<4;i++) slide.Ring(Zero,left,24+3*i,10.5f,2,2,20);
        return slide;
    }
}
