using System;
using System.Collections.Generic;
using System.Numerics;

namespace Princeps.Field;

// One volunteer may remain with an advancing player. Reinforcements are still
// chosen nearby. Only a receiver who has already joined may follow this trail.
public sealed class Escort
{
    public int Leader {get;private set;}=-1;
    public int Unit {get;private set;}=-1;
    public long Body {get;private set;}
    public int Legs {get;private set;}
    public int Count=>points.Count;
    public float Last {get;private set;}
    public const float Limit=114;
    readonly record struct Step(Vector3 Point,float At);
    readonly List<Step> points=new(26);

    static float Metres(Vector3 from,Vector3 to)
    {
        Vector3 delta=to-from;
        return MathF.Sqrt(delta.X*delta.X+delta.Z*delta.Z);
    }
    public void End()
    {
        points.Clear();
        Leader=Unit=-1;
        Body=Legs=0;
        Last=0;
    }
    public bool Matches(int pilot,int id,long identity)=>
        Leader>0 && Leader==pilot && Unit==id && id>0 && Body==identity && identity!=0 && id!=pilot;
    public bool Start(int pilot,int receiver,long identity,float now,Vector3 at)
    {
        End();
        if(pilot<=0 || receiver<=0 || pilot==receiver || identity==0 || !float.IsFinite(at.LengthSquared()+now))
            return false;
        Leader=pilot;
        Unit=receiver;
        Body=identity;
        Last=now;
        points.Add(new(at,now));
        return true;
    }
    public bool Trace(int pilot,int receiver,long identity,float now,Vector3 at,Vector3 friend)
    {
        if(!Matches(pilot,receiver,identity) || !float.IsFinite(now+at.LengthSquared()+friend.LengthSquared()) ||
           now<Last || now<points[^1].At || now-points[^1].At>3.6f || Metres(at,friend)>Limit ||
           Metres(at,points[^1].Point)>19)
        {
            End();
            return false;
        }
        while(points.Count>0 && (points.Count>=25 || now-points[0].At>22))points.RemoveAt(0);
        if(points.Count>1 && Metres(at,points[^1].Point)<4.7f && Metres(at,points[^2].Point)<5.5f)
            points[^1]=new(at,now);
        else points.Add(new(at,now));
        return true;
    }
    // Follow actual positions, choosing the most recent legal stop in reach.
    // Never extrapolate into unseen terrain. Battle navigation handles the path to the point.
    public bool Next(float now,Vector3 friend,IField floor,out Vector3 rally)
    {
        rally=default;
        if(points.Count<2 || Unit<0 || floor==null || !float.IsFinite(now+friend.LengthSquared()) ||
           now-Last<1.65f || now-points[^1].At>.82f || now<points[^1].At)return false;
        var current=points[^1].Point;
        float gap=Metres(friend,current);
        if(gap<12 || gap>Limit)return false;
        for(int i=points.Count-1;i>=0;i--)
        {
            var p=points[i].Point;
            float length=Metres(friend,p);
            if(length<6f || length>48 || Metres(p,current)>gap-5)continue;
            if(i==points.Count-1 && gap<18 && points.Count>2) continue;
            if(!floor.Ground(p,out float h) || !float.IsFinite(h) || Math.Abs(h-p.Y)>1.05f)continue;
            rally=new(p.X,h,p.Z);
            return true;
        }
        return false;
    }
    public void Sent(float now)
    {
        if(Unit<=0 || now<Last || !float.IsFinite(now))throw new InvalidOperationException("Escort expired");
        Legs++;
        Last=now;
    }
}
