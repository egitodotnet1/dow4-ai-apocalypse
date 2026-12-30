using System;
using System.Collections.Generic;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Private input trial only. Lead a normally produced squad along a coarse route using W and mouse look.
// The engine owns formation, terrain permissions, speed, visibility and combat. No position writes.
public sealed class March
{
    readonly Survey floor;
    readonly Vector3 home;
    List<int> cells;
    int cursor;
    float best,when;
    Vector3 destination;
    bool plotted;
    const float finishRange=3.2f;
    public bool Finished {get;private set;}
    public bool Blocked {get;private set;}
    public int Resumes {get;private set;}
    public int Advanced {get;private set;}
    public Vector3 Destination=>cells.Count>0?floor.Point(cells[^1]):home;
    public March(Survey seen,Vector3 anchor,Vector3 origin,float now)
    {
        if(!seen.Done || !float.IsFinite(origin.LengthSquared()+anchor.LengthSquared()+now)) throw new ArgumentException();
        floor=seen;home=anchor;Replan(origin,now);
    }
    public void Replan(Vector3 here,float now)
    {
        if(Blocked || Finished)return;
        cells=floor.Plan(here,home);
        cursor=0;
        when=now;best=float.MaxValue;
        Resumes++;
        if(cells.Count==0 || floor.Rejected>=12 || Resumes>32) { Blocked=true;return; }
        if(!plotted) { destination=Destination;plotted=true; }
        // A replan can sever the remaining corridor. Do not call a dead end a successful arrival.
        if(Flat(Destination-destination).LengthSquared()>finishRange*finishRange) Blocked=true;
    }
    static Vector3 Flat(Vector3 v)=>new(v.X,0,v.Z);
    public Input Advance(Vector3 foot,float heading,float pitch,float gain,float now,float dt)
    {
        if(Finished || Blocked || dt<0 || gain<=0 || !float.IsFinite(foot.LengthSquared()+now+gain+dt+pitch+heading))return default;
        int nearest=cursor;
        float range=float.MaxValue;
        for(int j=cursor;j<Math.Min(cursor+10,cells.Count);j++)
        {
            float d=Flat(floor.Point(cells[j])-foot).LengthSquared();
            if(d<range) {nearest=j;range=d;}
        }
        if(nearest>cursor)
        {
            Advanced+=nearest-cursor;
            cursor=nearest;when=now;best=float.MaxValue;
        }
        if(cursor+1==cells.Count && range<finishRange*finishRange &&
           Flat(destination-foot).LengthSquared()<finishRange*finishRange)
        {
            Finished=true;return default;
        }
        int last=cells.Count-1;
        // Never aim three grid squares past a corner on a narrow crossing.
        // The centre of a diagonal step is 1.59 m from both adjacent cells.
        // Once inside that band the nearest cell may already be behind the soldier.
        int chase=range<1.80f*1.80f?Math.Min(cursor+1,last):cursor;
        for(int j=chase+1;j<=Math.Min(cursor+3,last);j++)
        {
            var toTurn=Flat(floor.Point(cells[j-1])-foot);
            var beyond=Flat(floor.Point(cells[j])-floor.Point(cells[j-1]));
            if(toTurn.LengthSquared()>1.5f*1.5f &&
               Dot(toTurn,beyond)<.79f*toTurn.Length()*beyond.Length())break;
            chase=j;
        }
        var goal=Flat(floor.Point(cells[chase])-foot);
        float distance=goal.Length();
        if(distance<best-.27f) {best=distance;when=now;}
        float pause=now-when;
        if(pause>3.35f)
        {
            // Plan omits the source. When the first step is blocked the nearest cell can itself
            // be unreachable. Rejecting the second one leaves a one-step pocket at the origin.
            int denied=range>1.35f*1.35f?cursor:Math.Min(cursor+1,last);
            floor.Reject(cells[denied]);
            Replan(foot,now);
            return default;
        }
        float yaw=MathF.Atan2(goal.X,goal.Z)/Runner.Rad;
        float diff=MathF.IEEERemainder(yaw-heading,360);
        float limit=Math.Clamp(dt*245,3,68);
        return new Input(Yaw:Math.Clamp(diff,-limit,limit)/gain,Pitch:Math.Clamp(-5-pitch,-limit,limit)/gain,
            Ahead:Math.Abs(diff)<66?1:0,Sprint:pause<1.34f && Math.Abs(diff)<41);
    }
}
