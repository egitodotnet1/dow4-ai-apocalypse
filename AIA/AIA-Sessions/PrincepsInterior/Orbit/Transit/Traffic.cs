using System;
using System.Numerics;
using Princeps.Sunreach;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// Every query uses the current cathedral transform and all moving collision
// partitions. The landing ground is the skid plane, never a whole ignored wing.
// Do not add the probing craft to its own sweep set.
internal sealed class Traffic : IFlightWorld
{
    internal readonly District City;
    internal readonly Sand Land;
    internal int Casts {get;private set;}
    internal int Contacts {get;private set;}
    internal Vector3 Last {get;private set;}
    internal float LastRadius {get;private set;}
    internal Action<Discharge> Weapon {get;set;}
    internal Func<Vector3,Vector3,float,float,float> Other {get;set;}

    // Large movement probes also check aircraft rotors. Actual discharges
    // are tested against individual animated surfaces by the shot resolver.
    internal Func<Vector3,Vector3,float,float,float> Intruder {get;set;}

    internal Traffic(District district,Sand ground)
    {
        City=district;
        Land=ground;
    }

    public float Height(float x,float z)=>Land.Height(x,z);

    internal float Cast(Vector3 origin,Vector3 unit,float range,float radius)
    {
        if(range<=0)return 0;
        var f=City.Frame;
        var p=f.Recover(origin);
        var d=Transform(unit,Quaternion.Conjugate(f.Turn));
        float t=Math.Clamp(Dot(new Vector3(0,90,0)-p,d),0,range);
        if((p+t*d-new Vector3(0,90,0)).LengthSquared()>Pow(142+radius,2))return range;
        Casts++;
        var hit=City.Hull.Trace(p,d,range,radius);
        if(hit<range-.0001f)
        {
            Contacts++;
            Last=p+d*hit;
            LastRadius=radius;
        }
        return hit;
    }

    public float Sweep(Vector3 origin,Vector3 unit,float range,float radius)
    {
        float bound=Land.Reach(origin,unit,range,radius);
        bound=Cast(origin,unit,bound,radius);
        if(Other!=null)bound=Other(origin,unit,bound,radius);
        return radius>=.08f&&Intruder!=null?Intruder(origin,unit,bound,radius):bound;
    }

    public void Fire(Discharge shot)=>Weapon?.Invoke(shot);
}
