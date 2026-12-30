using System;
using System.Collections.Generic;
using System.Numerics;

namespace Princeps.Field;

// Read-only guide to an advancing friendly unit. A short stop to fire or turn
// should not send the player chasing a different squad.
public sealed class Column
{
    readonly record struct Seen(long Key,Vector3 Point,float Time,float Moving);
    readonly Dictionary<int,Seen> reports=new();
    readonly List<int> retired=new();
    int current=-1,next=-1;
    float best,stamp;
    Vector3 origin,goal;
    public int Unit=>current;
    public int Metres {get;private set;}
    public Vector3 Point {get;private set;}

    public void Reset()
    {
        reports.Clear();
        current=next=-1;
        Metres=0;
    }
    public void Start(float now,Vector3 foot)
    {
        if(now<stamp || now>stamp+2.1f)Reset();
        stamp=now;
        origin=foot;
        best=float.PositiveInfinity;
        next=-1;
        retired.Clear();
        foreach(var entry in reports)if(now-entry.Value.Time>1.9f)retired.Add(entry.Key);
        foreach(int id in retired)reports.Remove(id);
    }
    public void Read(int id,long key,Vector3 point,bool assigned)
    {
        if(id<0 || key==0 || !float.IsFinite(point.LengthSquared()))return;
        float moving=float.NegativeInfinity;
        bool match=reports.TryGetValue(id,out var past) && past.Key==key;
        if(match && stamp>past.Time)
        {
            float elapsed=stamp-past.Time;
            float dx=point.X-past.Point.X,dz=point.Z-past.Point.Z;
            float speed=MathF.Sqrt(dx*dx+dz*dz)/elapsed;
            moving=assigned && speed is >.76f and <14 && elapsed<.94f?stamp:past.Moving;
        }
        reports[id]=new(key,point,stamp,moving);
        bool same=id==current && match;
        float range=Vector3.Distance(point,origin);
        if(stamp-moving>(same?2.6f:.53f) || range>240 || !float.IsFinite(range))return;
        float cost=range*(same?.53f:1)+(same?0:8);
        if(cost>=best)return;
        best=cost;goal=point;next=id;
    }
    public bool Finish()
    {
        current=next;
        if(current<0)return false;
        Point=goal;
        Metres=(int)MathF.Round(Vector3.Distance(origin,goal));
        return true;
    }
    public float Bearing(Vector3 at,float yaw)
    {
        var line=Point-at;
        float turns=MathF.Atan2(line.X,line.Z)*180/MathF.PI-yaw;
        return MathF.IEEERemainder(turns,360);
    }
}
