using System;
using System.Numerics;
using static System.MathF;

namespace Princeps.Transit;

// Keep enough thrust to brake the outward component of the velocity.
// The normal directional controller still chooses the desired velocity.
// Call after its acceleration limit and before integrating the substep.
internal static class FlightLimit
{
    // Simultaneous X and Z stops cost at most sqrt(2) times this amount.
    // The common braking budget is 35 m/s², also available to both rotors.
    const float Brake=24.5f,Coast=.036f;
    const float Edge=Airframe.Edge-.032f;

    static float Bound(float p,float old,float candidate,float step)
    {
        if(candidate==0)return 0;
        float toward=CopySign(1,candidate);
        float outward=old*toward;
        float speed=Abs(candidate);
        // Reserve half of each velocity for this trapezoid step, then a
        // small coast and the exact constant-deceleration stopping distance.
        float free=Edge-p*toward-step*.5f*outward;
        float slack=Coast+.5f*step;
        if(free>=speed*(slack+speed/(2*Brake)))return candidate;
        float offset=Brake*slack;
        float cap=Sqrt(offset*offset+2*Brake*Max(0,free))-offset;
        return toward*Max(0,cap);
    }

    internal static Vector3 Glide(Vector3 pos,Vector3 old,Vector3 next,float step,float rate)
    {
        float x=Bound(pos.X,old.X,next.X,step);
        float z=Bound(pos.Z,old.Z,next.Z,step);
        if(x==next.X&&z==next.Z)return next;
        float dx=x-old.X,dz=z-old.Z;
        float budget=step*rate;
        if(dx*dx+dz*dz<=budget*budget)return new(x,next.Y,z);
        // First reserve only the required deceleration on each axis. Then
        // retain as much of the requested tangential turn as the thrust
        // circle permits. Unreachable reset poses still obey the rate limit.
        float bx=Bound(pos.X,old.X,old.X,step)-old.X;
        float bz=Bound(pos.Z,old.Z,old.Z,step)-old.Z;
        float demand=bx*bx+bz*bz;
        if(demand>budget*budget)budget=step*Max(rate,35);
        float spare=budget*budget-demand;
        if(spare<=0)
        {
            float fraction=budget/Sqrt(demand);
            return new(old.X+bx*fraction,next.Y,old.Z+bz*fraction);
        }
        float ux=dx-bx,uz=dz-bz;
        float slope=bx*ux+bz*uz;
        float weight=ux*ux+uz*uz;
        float t=spare/Max(1e-16f,Sqrt(slope*slope+weight*spare)+slope);
        t=Min(1,t);
        return new(old.X+bx+ux*t,next.Y,old.Z+bz+uz*t);
    }
}
