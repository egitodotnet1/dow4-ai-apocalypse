using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

internal sealed class RotorHull
{
    internal static readonly RotorHull Light=new(false),Heavy=new(true);
    internal readonly Vector3 RightGun,LeftGun,LeftPod,RightPod,Eye;
    internal readonly Vector4[] Probes;
    internal readonly Rotor[] Blades;

    RotorHull(bool ferry)
    {
        Blades=ferry ? Rotor.Heavy : Rotor.Scout;
        var nose=ferry ? new Vector3(0,.745f,10.71f) : Zero;
        LeftGun=nose+new Vector3(-.1839833f,.3912827f,4.1647872f);
        RightGun=nose+new Vector3(.3179948f,.3935098f,4.1586687f);
        if (ferry)
        {
            LeftPod=new(-4.16f,2.38f,11.05425f);
            RightPod=new(4.16f,2.38f,11.054232f);
            Eye=new(-.137f,7.41f,10.50f);
            Probes=new Vector4[]
            {
                new(0,1.65f,13.44f,1.54f),new(0,4.58f,9.5f,3.18f),
                new(-4.1f,2.4f,9.97f,1.32f),new(4.1f,2.4f,9.97f,1.32f),
                new(-2.14f,2.61f,4.24f,2.5f),new(2.14f,2.61f,4.24f,2.5f),
                new(-2.14f,2.61f,.11f,2.5f),new(2.14f,2.61f,.11f,2.5f),
                new(-2.14f,2.61f,-3.72f,2.5f),new(2.14f,2.61f,-3.72f,2.5f),
                new(0,2.76f,-4.81f,2.06f),new(-4.76f,3.53f,-7.45f,2.17f),
                new(4.76f,3.53f,-7.52f,2.17f)
            };
        }
        else
        {
            LeftPod=new(-2.04f,1.49f,2.0075643f);
            RightPod=new(2.04f,1.49f,2.0075545f);
            Eye=new(-.137f,3.93f,2.23f);
            Probes=new Vector4[]
            {
                new(0,1.08f,3.39f,.98f),new(0,2.15f,1.02f,2.02f),
                new(-2.03f,1.54f,1.44f,.84f),new(2.03f,1.54f,1.44f,.84f),
                new(-2.2f,2.86f,-2.7f,1.48f),new(2.15f,2.89f,-2.76f,1.48f),
                new(0,3.11f,-3.96f,.92f),new(0,2.09f,-1.21f,1.56f)
            };
        }
    }

    // Bounds on the two pitched rotor discs, first a cheap enclosing sphere
    // and then small, overlapping discs when the broad check sees a wall.
    Vector3 Centre(int i)
    {
        Rotor r=Blades[i];
        float bias=Blades==Rotor.Heavy ? i==0 ? 1.18f : .88f : i==0 ? .73f : .54f;
        return r.Hub-r.Axis*bias;
    }

    internal float Support(IFlightWorld world,Vector3 at,Quaternion turn)
    {
        float floor=Airframe.Ground(world,at);
        foreach (var p in Probes)
        {
            var q=Transform(new Vector3(p.X,p.Y,p.Z),turn);
            floor=Max(floor,Airframe.Ground(world,at+q)-q.Y+p.W);
        }
        for (int i=0;i<2;i++)
        {
            var hub=Transform(Centre(i),turn);
            var axis=Transform(Blades[i].Axis,turn);
            float dip=Blades[i].Radius*Sqrt(Max(0,1-axis.Y*axis.Y));
            floor=Max(floor,Airframe.Ground(world,at+hub)-hub.Y+dip+.35f);
        }
        return floor;
    }

    static bool Hit(IFlightWorld world,in Aircraft prev,Vector3 at,Quaternion q,Vector3 p,float radius)
    {
        var a=prev.Feet+Transform(p,prev.Rotation);
        var b=at+Transform(p,q);
        return Obstructed(world,a,b,radius);
    }

    internal bool Blocked(IFlightWorld world,in Aircraft prev,Vector3 at,Quaternion q)
    {
        foreach (var p in Probes)
            if (Hit(world,prev,at,q,new(p.X,p.Y,p.Z),p.W)) return true;
        for (int i=0;i<2;i++)
        {
            var rotor=Blades[i];
            var h=Centre(i);
            if (!Hit(world,prev,at,q,h,rotor.Radius+.25f)) continue;
            // Swept disk. The first pass catches all phases so a tower cannot
            // slip between blades on a slow frame, or during a pivot in place.
            if (Hit(world,prev,at,q,h,rotor.Radius*.52f)) return true;
            var u=Normalize(Cross(UnitZ,rotor.Axis));
            var v=Cross(rotor.Axis,u);
            for (int sector=0;sector<10;sector++)
            {
                float a=sector*(Tau/10);
                var p=h+rotor.Radius*.73f*(u*Cos(a)+v*Sin(a));
                if (Hit(world,prev,at,q,p,rotor.Radius*.425f)) return true;
            }
        }
        return false;
    }
}
