using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// For a selected squad, a dash requests one short legal move. Never modify the speed, physics or cost of a DW4 unit.
public sealed class DashMove
{
    int seen=-1;
    bool pending;
    float expires;
    Vector3 goal,direction;
    public bool Following {get;private set;}
    public void Reset() { Cancel();seen=-1; }
    public void Cancel() { pending=Following=false; }

    // True means preserve the outstanding native order this frame.
    public bool Check(Runner actor,Vector3 at,float t,Vector3 desired,bool moving,out Vector3? steer)
    {
        steer=null;
        if(seen<0) seen=actor.Dashes-(actor.Dodging?1:0);
        if(seen!=actor.Dashes)
        {
            seen=actor.Dashes;
            pending=true;Following=false;
            direction=actor.DashHeading;
            expires=t+.20f;
        }
        if(t>=expires || desired.LengthSquared()>.001f && Dot(direction,desired)<-.16f) Cancel();
        if(pending) { steer=direction;return false; }
        if(!Following) return false;
        if(!moving || Dot(goal-at,direction)<.14f) { Cancel();return false; }
        return true;
    }

    public bool Clear(IField surface,Vector3 at,Vector3 heading,float distance)
    {
        float y=at.Y;
        for(float u=.23f;u<=distance+.23f;u+=.23f)
        {
            if(!surface.Ground(at+heading*Math.Min(u,distance),out float h) || !float.IsFinite(h) || Math.Abs(h-y)>.60f) return false;
            y=h;
        }
        return true;
    }
    public void Accept(Runner actor,Vector3 at,Vector3 to,float time)
    {
        if(!pending || actor.Dashes!=seen || Dot(to-at,direction)<.1f) return;
        pending=false;Following=true;goal=to;
        expires=time+.55f+Distance(to,at)/Math.Max(2.2f,Gait.For(actor.Body).Walk*.8f);
    }
}
