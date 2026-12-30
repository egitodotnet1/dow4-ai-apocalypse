using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Practice cover is a local prop. Only the on-foot controller queries its oriented box.
// It cannot change the game's navigation, projectile physics or orders.
public readonly record struct Barricade(Vector3 Base,Quaternion Orientation)
{
    public const float Height=.86f,HalfWidth=1.35f,HalfDepth=.266f;
    public float Lip=>Base.Y+Height;
    public Vector3 Local(Vector3 p)=>Transform(p-Base,Quaternion.Conjugate(Orientation));
    public bool Inside(Vector3 p)
    {
        var q=Local(p);
        return MathF.Abs(q.X)<=HalfWidth && MathF.Abs(q.Z)<=HalfDepth;
    }
    public bool Surface(Vector3 feet,out float level)
    {
        level=Lip;
        return feet.Y>=Lip-.001f;
    }
    public bool NearFace(Vector3 point)
    {
        var p=Local(point);
        return Math.Abs(p.X)<HalfWidth-.17f && Math.Abs(p.Z)<1.088f;
    }
    static bool Clip(float start,float delta,float lo,float hi,ref float enter,ref float leave)
    {
        if(Math.Abs(delta)<1e-7f) return start>=lo && start<=hi;
        float a=(lo-start)/delta,b=(hi-start)/delta;
        enter=Math.Max(enter,Math.Min(a,b));
        leave=Math.Min(leave,Math.Max(a,b));
        return enter<=leave;
    }
    bool Cross(Vector3 from,Vector3 to,float radius,float upper,float lower,out float at)
    {
        var a=Local(from);
        var v=Local(to)-a;
        at=0;
        float leave=1;
        return Clip(a.X,v.X,-HalfWidth-radius,HalfWidth+radius,ref at,ref leave) &&
               Clip(a.Y,v.Y,-.13f-upper,Height+lower,ref at,ref leave) &&
               Clip(a.Z,v.Z,-HalfDepth-radius,HalfDepth+radius,ref at,ref leave);
    }
    public bool Clear(Vector3 from,Vector3 to,float body,float radius)=>
        !Cross(from,to,radius,body,0,out _);
    public float Ray(Vector3 origin,Vector3 direction,float maximum,float radius)=>
        Cross(origin,origin+direction*maximum,radius,radius,radius,out var part)?maximum*part:maximum;
}

public sealed partial class Furniture
{
    public static Furniture Barrier()
    {
        var panel=new Furniture(Weapon.Native);
        var face=Quaternion.Identity;
        var kink=Quaternion.CreateFromAxisAngle(UnitZ,-.52f);
        const float width=Barricade.HalfWidth*2000;
        panel.Panel(new(0,310,0),new(width-78,824,399),face,0);
        panel.Panel(new(0,784,0),new(width,144,513),face,1);
        foreach(int side in new[]{-1,1})
        {
            panel.Panel(new(0,777,side*260),new(width-60,102,10),face,2);
            for(int i=-10;i<=10;i++)
                panel.Panel(new(119*i,777,side*265),new(60,112,2),kink,3);
            panel.Panel(new(side*1230,302,0),new(151,881,479),face,1);
            for(int i=-2;i<=2;i++)
            {
                panel.Panel(new(i*461,380,side*208),new(418,571,26),face,5);
                panel.Panel(new(i*461,388,side*227),new(384,516,17),face,0);
                for(int j=-1;j<=1;j++)
                    panel.Panel(new(i*461,435+66*j,side*244),new(259,23,19),face,1);
                foreach(int pin in new[]{-1,1})
                    foreach(int h in new[]{168,610})
                    {
                        var v=new Vector3(i*461+pin*161,h,side*240);
                        panel.Revolve(v,face,6,(-12,.5f,0),(-12,18,0),(7,18,1),(13,14,1),(13,.5f,2));
                    }
            }
        }
        return panel;
    }
}
