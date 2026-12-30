using System;

namespace Princeps.Field;

// Keep one native sniper attack alive through the transition from moving to aiming.
// A click is never permission to chase. Movement, lost visibility and return take priority.
public enum FireEnd { Keep, Released, Hidden, Shifted, Elapsed }

public readonly record struct Precision(bool Scoped,bool Moving,float Began)
{
    public float MaxStep=>!Scoped?.19f:Moving?.86f:.43f;
    public float Grace=>Scoped?3.08f:1.26f;
    public FireEnd Read(float now,float lastOrder,float shift,bool melee,bool leaving,bool lost)
    {
        if(leaving)return FireEnd.Released;
        if(lost)return FireEnd.Hidden;
        if(!float.IsFinite(now+lastOrder+shift) || shift<0 || shift>=(melee?3.65f:MaxStep))return FireEnd.Shifted;
        if(now<lastOrder || now-lastOrder>=(melee?2.78f:Grace))return FireEnd.Elapsed;
        return FireEnd.Keep;
    }
    public bool Maintain(bool same,bool firing,float now)=>
        same && Scoped && firing && now>=Began && now-Began<2.58f;
}
