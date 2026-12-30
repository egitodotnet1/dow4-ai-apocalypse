using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static System.MathF;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

public enum TankSide { Any, Port, Starboard, Rear }

// Feet is the standing point immediately outside the tread. Approach is one
// step farther out, facing back toward the tank when entering. Outward is flat.
public readonly record struct TankStep(TankSide Side, Vector3 Feet, Vector3 Approach,
                                       Vector3 Outward, bool Forward);

// The owner checks the actual infantry capsule against movement, heat and
// live occupants along the full segment. Exclude the requesting actor.
public delegate bool TankPassage(Vector3 from,Vector3 to,float height,float radius);

public static class TankAccess
{
    public const float Reach=2.25f;
    public const float SpeedLimit=.72f;

    public static bool Stopped(Tank tank)
        => tank!=null && tank.Speed<=SpeedLimit && tank.Feedback.Lift<=.095f &&
           Unit(tank.State.Rotation) && Sane(tank.State.Feet) && !tank.Blocked;

    static bool Ready(Tank t,IFlightWorld ground,TankPassage clear,float h,float r)
        => ground!=null && clear!=null && h is >=1.2f and <=3.1f && r is >=.24f and <=.67f &&
           h>r*2+.14f && Stopped(t);

    // A different pad on each side of the sponsons avoids the barrel arcs.
    // Distances follow the rest-space W25 and Gladius kits, in metres.
    static void Flank(bool ork,TankSide side,bool front,out Vector3 offset,
                      out Vector3 normal,out float width)
    {
        if (side==TankSide.Rear)
        {
            width=ork ? 10.25f : 7.78f;
            normal=-UnitZ;
            offset=ork ? 1.52f*UnitX : Zero;
            return;
        }
        width=ork ? 4.54f : 5.12f;
        normal=side==TankSide.Port ? -UnitX : UnitX;
        offset=UnitZ*(ork ? front ? 2.53f : -3.8f : front ? 4.67f : -4.76f);
    }

    static bool Supported(IFlightWorld floor,ref Vector3 p,float radius)
    {
        float y=floor.Height(p.X,p.Z);
        if (!(y>-59 && Abs(p.Y-y)<1.04f && Abs(p.X)<1258.8f && Abs(p.Z)<1258.8f)) return false;
        p.Y=y;
        if (floor is IRoad mask && !mask.Passable(p.X,p.Z,radius)) return false;
        // Include the perimeter of the boot area. A clear centre can be right
        // next to a ledge, with no safe place to stand or make the first step.
        for (int i=0;i<8;i++)
        {
            var edge=p+Forward(i*(PI*.25f))*radius;
            float d=Abs(floor.Height(edge.X,edge.Z)-y);
            if (!(d<=.09f+.41f*radius)) return false;
        }
        return true;
    }

    static bool Step(Tank t,IFlightWorld ground,TankPassage clear,float h,float r,
                     TankSide side,bool front,Vector3? boarding,out TankStep step)
    {
        step=default;
        var state=t.State;
        Flank(t.IsOrk,side,front,out var offset,out var normal,out float width);
        var axis=Transform(normal,state.Rotation);
        var outwards=Normalize(Flat(axis));
        // On a cross slope the upper end of an upright actor can lean back
        // toward the plating in tank space. Move the standing point outward.
        float extra=Max(0,-axis.Y)*h;
        var p=state.Feet+Transform(offset+normal*(width+r+.43f+extra),state.Rotation);
        if (boarding is Vector3 actor && Flat(actor-p).LengthSquared()>Reach*Reach) return false;
        if (!Supported(ground,ref p,r)) return false;
        if (Dot(p-state.Feet,axis)-extra<width+r+.15f) return false;
        var next=p+outwards*1.05f;
        if (!Supported(ground,ref next,r) || Abs(next.Y-p.Y)>.47f) return false;
        if (boarding is Vector3 at)
        {
            var delta=at-p;
            if (Abs(delta.Y)>.69f || Dot(delta,outwards)<-.57f ||
                !(Abs(at.Y-ground.Height(at.X,at.Z))<=.23f) || !clear(at,p,h,r)) return false;
        }
        if (!clear(p,next,h,r)) return false;
        step=new(side,p,next,outwards,front);
        return true;
    }

    public static bool TryStep(Tank tank,IFlightWorld ground,TankPassage clear,float height,float radius,
                               TankSide side,bool front,out TankStep step)
    {
        step=default;
        if (!Ready(tank,ground,clear,height,radius) || side is <TankSide.Port or >TankSide.Rear ||
            side==TankSide.Rear && front) return false;
        return Step(tank,ground,clear,height,radius,side,front,null,out step);
    }

    public static bool TryBoard(Tank tank,IFlightWorld ground,TankPassage clear,Vector3 feet,
                                float height,float radius,out TankStep step)
    {
        step=default;
        if (!Ready(tank,ground,clear,height,radius) || !Sane(feet) ||
            DistanceSquared(tank.State.Feet,feet)>15*15) return false;
        for (int i=0;i<5;i++)
        {
            var side=i==4 ? TankSide.Rear : i%2==0 ? TankSide.Port : TankSide.Starboard;
            if (Step(tank,ground,clear,height,radius,side,i is 2 or 3,feet,out step)) return true;
        }
        return false;
    }

    public static bool TryExit(Tank tank,IFlightWorld ground,TankPassage clear,float height,float radius,
                               TankSide prefer,out TankStep step)
    {
        step=default;
        if (!Ready(tank,ground,clear,height,radius)) return false;
        if (prefer==TankSide.Rear &&
            Step(tank,ground,clear,height,radius,TankSide.Rear,false,null,out step)) return true;
        var first=prefer==TankSide.Starboard ? TankSide.Starboard : TankSide.Port;
        var second=first==TankSide.Port ? TankSide.Starboard : TankSide.Port;
        for (int i=0;i<4;i++)
            if (Step(tank,ground,clear,height,radius,i<2 ? first : second,i%2==1,null,out step)) return true;
        return prefer!=TankSide.Rear &&
               Step(tank,ground,clear,height,radius,TankSide.Rear,false,null,out step);
    }
}
