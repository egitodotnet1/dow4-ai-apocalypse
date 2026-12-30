using System;
using System.Numerics;
using Princeps.Transit;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// Support-space queries are evaluated before a step is committed. Always
// allow an overlapping body to move away from the obstruction.
internal sealed class PersonalSpace
{
    readonly Front field;
    readonly Journey player;
    internal PersonalSpace(Front match,Journey trip)
    {
        field=match;
        player=trip;
        var motor=player.Rider;
        motor.People=Free;
        motor.Boom=Camera;
    }

    static bool Blocks(Vector3 p,Vector3 next,float high,Vector3 foot,float height,float radius)
    {
        if(next.Y>foot.Y+height-.09f||next.Y+high<foot.Y+.09f)return false;
        Vector3 a=p-foot,b=next-foot;
        float now=b.X*b.X+b.Z*b.Z;
        return now<radius*radius&&now<a.X*a.X+a.Z*a.Z-.000001f;
    }

    bool Free(Vector3 foot,Vector3 delta,float height)
    {
        if(player.Gliding)return true;
        Vector3 dest=foot+delta;
        if(player.Inside)
        {
            foreach(var q in field.West.Seats)
                if(q.Present&&Blocks(foot,dest,height,q.Feet,q.Unit.Height,.635f))return false;
        }
        else if(player.Rider.OnDeck)
        {
            foreach(var m in field.Infantry.Roster)
                if(!m.Player&&m.OnBoard&&Blocks(foot,dest,height,m.Feet,m.Height,m.Radius+.28f))return false;
        }
        return true;
    }

    float Camera(Vector3 eye,Vector3 ray,float max,float radius)
    {
        // The shoulder boom can face a passenger or their equipment even
        // while the reticle is pointing out through a clear door.
        if(player.Inside)
        {
            float span=Min(max,1.425f);
            foreach(var q in field.West.Seats)
            {
                if(!q.Present)continue;
                var extra=new Vector3(.405f,0,.372f);
                span=Cabin.Box(eye,ray,q.Feet-extra,q.Feet+extra+UnitY*(q.Unit.Height+.045f),radius,span);
            }
            return span;
        }
        if(player.Rider.OnDeck)
        {
            foreach(var m in field.Infantry.Roster)
            {
                if(m.Player||!m.OnBoard||DistanceSquared(eye,m.Feet)>21)continue;
                var side=new Vector3(m.Radius,0,m.Radius);
                max=Cabin.Box(eye,ray,m.Feet-side,m.Feet+side+UnitY*m.Height,radius,max);
            }
        }
        return max;
    }
}
