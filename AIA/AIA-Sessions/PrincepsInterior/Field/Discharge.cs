using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// A curve for the ejection port and spent brass. Visual only. Impact and damage remain in DW4.
public readonly record struct Ejection(Vector3 Origin,Vector3 Velocity,Quaternion Axis,float Spin)
{
    public const float Lifetime=.76f;
    public static Ejection At(Vector3 port,Quaternion rotation,Vector3 motion,int count)
    {
        float speed=1.83f+.13f*(count%4);
        float up=1.22f+.075f*(count%7);
        motion.Y=0;
        motion=motion.LengthSquared()>49?Normalize(motion)*7:motion;
        var velocity=Transform(new Vector3(speed,up,-.69f-(count%3)*.09f),rotation)+motion;
        return new(port,velocity,rotation,24.3f+(count%3)*3.8f);
    }
    public Link Position(float age)
    {
        float t=Math.Clamp(age,0,Lifetime);
        var roll=Quaternion.CreateFromYawPitchRoll(t*Spin,-3.9f*t,7.14f*t);
        return new(Origin+Velocity*t-UnitY*(4.905f*t*t),Quaternion.Normalize(Axis*roll));
    }
    public static float Light(float age)
    {
        if(age<0 || age>=.064f) return 0;
        float x=age/.064f;
        return MathF.Sqrt(1-x)*(.42f+.58f*MathF.Cos(x*2.92f)*MathF.Cos(x*2.92f));
    }
    public static bool Throws(Weapon weapon)=>weapon is Weapon.Sniper or Weapon.Bolter;
}
public sealed partial class Furniture
{
    public static Furniture Case()
    {
        var shell=new Furniture(Weapon.Native);
        var flat=Quaternion.Identity;
        shell.Revolve(Zero,flat,20,
            (-26,.1f,2),(-26,5.8f,2),(-26,7.1f,3),(-25.2f,8,1),(-22.6f,8,3),(-22,6.1f,0),
            (-20,6.1f,2),(-19.5f,7.8f,1),(9,7.45f,3),(15,5.3f,3),(23,5.3f,3),(23.5f,4.55f,1),
            (17,4.5f,2),(16,.1f,2));
        shell.Revolve(Zero,flat,12,(-26.5f,.1f,1),(-26.5f,2.5f,1),(-26,2.9f,0));
        return shell;
    }
    public static Furniture Flame()
    {
        var light=new Furniture(Weapon.Native);
        var origin=Quaternion.Identity;
        light.Revolve(Zero,origin,10,(-5,.01f,0),(6,24,0),(34,35,0),(102,16,0),(183,.1f,0));
        for(int i=0;i<7;i++)
        {
            float f=MathF.PI*i*2/7;
            var turn=Quaternion.CreateFromAxisAngle(UnitZ,f);
            float length=i%2==0?166:107;
            var jet=turn*Quaternion.CreateFromAxisAngle(UnitY,.49f+.092f*(i%3));
            light.Revolve(Transform(new Vector3(12,0,13),turn),jet,6,
                (0,.1f,0),(20,11,0),(length*.61f,4.8f,0),(length,.1f,0));
        }
        return light;
    }
}
