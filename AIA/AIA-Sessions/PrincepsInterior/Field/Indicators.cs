using System;
using System.Numerics;

namespace Princeps.Field;

// A decrease belongs to the selected squad. It can come from any member in that squad.
public struct Condition
{
    public float Health {get;private set;}
    public float Maximum {get;private set;}
    public float LastLoss {get;private set;}
    public float Served {get;private set;}
    public float Fraction=>Maximum>0?Math.Clamp(Health/Maximum,0,1):0;
    public bool Valid=>Maximum>0;
    public bool Read(float hp,float maximum,float now)
    {
        if(!float.IsFinite(hp+maximum+now) || hp<0 || maximum<=0) return false;
        // A roster or upgrade change can lower the maximum without a hit.
        float loss=Valid?Math.Min(maximum,Health)-hp:0;
        Health=hp;Maximum=maximum;
        if(loss<=.01f) return false;
        float power=Math.Clamp(.17f+loss*6.8f/maximum,.17f,.85f);
        Served=Math.Min(.89f,Math.Max(power,Flash(now)+power*.25f));
        LastLoss=now;
        return true;
    }
    public float Flash(float now)
    {
        float t=Math.Clamp(1-(now-LastLoss)/.47f,0,1);
        return Served*t*t;
    }
    public static float Bearing(Vector3 offset,float heading)
    {
        if(!float.IsFinite(offset.X+offset.Z+heading) || offset.X*offset.X+offset.Z*offset.Z<.01f) return float.NaN;
        return MathF.IEEERemainder(MathF.Atan2(offset.X,offset.Z)/Runner.Rad-heading,360f);
    }
    public static bool Supply(int slot,int segments,int loaded,int size)
    {
        if(slot<0 || slot>=segments || loaded<=0 || size<=0) return false;
        return (long)slot*size < (long)Math.Min(size,loaded)*segments;
    }
}
