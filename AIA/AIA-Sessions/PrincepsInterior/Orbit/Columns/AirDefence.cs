using System;
using System.Numerics;
using Princeps.Transit;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Sunreach;

internal readonly record struct AirVolley(AirShot Shot,int Plane,Part Part,int Damage,Vector3 Impact,bool Fatal);

internal sealed partial class AirDefence : IAirLine
{
    readonly AirGuard[] gunners=new AirGuard[Boarders.Slots-1];
    readonly AirShot[] flying=new AirShot[Boarders.Slots-1];
    double now;
    int active=-1;
    internal readonly double[] Assigned=new double[2],Near=new double[2],Open=new double[2],Following=new double[2];
    readonly long[] observed=new long[5];
    internal bool Reported(int index)=>index>0&&index<4&&observed[index]!=0&&
        Planes[index]?.Key==observed[index]&&Planes[index].Present&&front.Match.Result==Outcome.Open;
    internal bool ReportedByOrks()=>Planes[4]?.Present==true&&observed[4]!=0&&Planes[4].Key==observed[4]&&front.Match.Result==Outcome.Open;
    internal int Notices,Locks,WestShots,EastShots,Cancelled,Takes,Falls,Wake,Hits,Failed;
    internal float Furthest,Nearest=float.MaxValue,PeakError;
    internal Action<AirShot,int> Trigger {get;set;}
    internal Action<AirVolley> Impact {get;set;}
    internal int Shots=>WestShots+EastShots;
    internal double Now=>now;

    bool Duty(Marine m)=>m.AtWatch&&m.Watch>=0&&m.Move<.16f&&board.Available(m,m.Side)&&
        CommandGun.Sites(front.Match).Owner==m.Side&&field.Combat&&front.Match.Result==Outcome.Open;

    public bool Identify(in AirOperator shooter,in AirMark prior,out AirMark current)
    {
        current=default;
        if((uint)active>=gunners.Length||shooter.Slot!=active)return false;
        var m=board.Roster[active];
        if(m.Life!=shooter.Life||!m.Loaded||!Duty(m)||!shooter.Loaded||m.Side!=shooter.Side)return false;
        var foe=Match(prior.Key);
        if(!See(m,foe))return false;
        current=foe.Read();
        return true;
    }

    public bool Fire(in AirShot shot)
    {
        int i=shot.Shooter.Slot;
        if(i!=active||(uint)i>=flying.Length||flying[i].Length>0||!Identify(shot.Shooter,shot.Mark,out var mark)||
           mark!=shot.Mark||shot.Time!=now||shot.From!=shot.Shooter.Muzzle)return false;
        var m=board.Roster[i];
        var plane=Match(mark.Key);
        if(plane==null||shot.Length<=0||shot.Length>AirGuard.Range||
           !AirGuard.Solve(shot.Shooter,mark,out var direction,out float span)||
           DistanceSquared(direction,shot.Direction)>1e-10f||Abs(shot.Length-span)>.0001f)return false;
        float error=Distance(m.Elevated.Axis,shot.Direction);
        if(m.Elevated.Strength<1||error>.00006f)return false;
        var eye=front.City.Frame.Project(m.Sight);
        var hand=shot.From-eye;
        // A long muzzle beyond a parapet cannot start on the far side of a wall.
        if(hand.LengthSquared()<.001f||!Clear(m,plane,eye,Normalize(hand),hand.Length(),false)||
            !Clear(m,plane,shot.From,shot.Direction,span,true))
        {
            Screened++;
            return false;
        }
        board.Spend(m,front.City.Frame.Recover(shot.End));
        flying[i]=shot;
        if(m.Side==1)WestShots++;else EastShots++;
        PeakError=Max(error,PeakError);
        Furthest=Max(Furthest,span);
        Nearest=Min(Nearest,span);
        Trigger?.Invoke(shot,plane.Id);
        return true;
    }

    // The world-space round is committed. It cannot turn, retarget a new
    // life or wait for the next owner of the post. Use the actual skin and
    // interpolate the target's translation to the arrival instant.
    void Travel(int i)
    {
        var shot=flying[i];
        if(shot.Length<=0||now<shot.Time+shot.FlightTime)return;
        flying[i]=default;
        var track=Match(shot.Mark.Key);
        if(track==null||!track.Vulnerable||track.Side==shot.Shooter.Side)
        {
            Cancelled++;
            return;
        }
        var follow=track.Pose.Velocity*(float)(now-shot.Time-shot.FlightTime);
        float stop=track.Surface(shot.From+follow,shot.Direction,shot.Length,Calibre,out var part);
        int injury=0;
        var m=board.Roster[i];
        if(part!=Part.None&&stop>.01f&&stop<shot.Length&&
           Clear(m.Life==shot.Shooter.Life?m:null,track,shot.From,shot.Direction,stop,true,shot.Shooter.Side))
        {
            bool brittle=part==Part.Engine||part==Part.Canopy||part==Part.Gun;
            int baseHit=shot.Shooter.Side>0?15:17;
            int points=track.Combatant?baseHit:brittle?baseHit:(baseHit+1)/2;
            injury=track.Wound(points,part);
        }
        bool takedown=injury>0&&track.Combatant&&!track.Present;
        if(injury>0)Hits++;else Failed++;
        if(takedown)
        {
            Falls++;
            if(m.Life==shot.Shooter.Life)m.Frags++;
        }
        Impact?.Invoke(new(shot,track.Id,part,injury,shot.From+stop*shot.Direction,takedown));
    }

    void Aim(int i,float dt,RailSites sites)
    {
        var m=board.Roster[i];
        var arm=gunners[i];
        bool was=arm.Key!=0;
        if(!Duty(m))
        {
            if(was)Wake++;
            arm.Clear();
            m.LookUntil=0;
            m.Elevated.Lower(dt,!m.OnBoard);
            return;
        }
        int team=m.Side>0?0:1;
        Assigned[team]+=dt;
        bool inRange=false,seen=false;
        var eye=front.City.Frame.Project(m.Sight);
        var old=Match(arm.Key);
        var previous=See(m,old)?old.Read():default;
        var frame=front.City.Frame;
        var man=m.Elevated.Set(m,front.Models,frame,dt,previous);
        arm.Begin(now,sites,man);
        foreach(var candidate in Planes)
        {
            if(candidate==null||candidate.Side!=-m.Side||!candidate.Vulnerable)continue;
            if(DistanceSquared(candidate.Centre,eye)<=AirGuard.Range*AirGuard.Range)inRange=true;
            if(candidate==old?previous.Key==0:!See(m,candidate))continue;
            seen=true;
            if(team==0||candidate.Id==4)observed[candidate.Id]=candidate.Key;
            if(arm.Offer(candidate.Read()))Notices++;
        }
        if(inRange)Near[team]+=dt;
        if(seen)Open[team]+=dt;
        active=i;
        try{arm.Tick(this);}
        finally{active=-1;}
        if(arm.Key==0)
        {
            if(was)Wake++;
            m.LookUntil=0;
            return;
        }
        if(!was)Takes++;
        Locks++;
        Following[team]+=dt;
        m.SkyHeading=Transform(arm.Look,Quaternion.Conjugate(frame.Turn));
        m.LookUntil=.18f;
    }

    internal void Tick(float dt)
    {
        if(!float.IsFinite(dt)||dt<=0||dt>.400001f)return;
        if(front.Match.Result!=Outcome.Open){Stop();return;}
        Array.Clear(observed);
        now+=dt;
        var sites=CommandGun.Sites(front.Match);
        for(int i=0;i<gunners.Length;i++)Travel(i);
        for(int i=0;i<gunners.Length;i++)Aim(i,dt,sites);
    }

    internal void Stop()
    {
        Array.Clear(observed);
        for(int i=0;i<gunners.Length;i++)
        {
            var m=board.Roster[i];
            m.Elevated.Lower(0,true);
            m.LookUntil=0;
            if(flying[i].Length>0)Cancelled++;
            flying[i]=default;
            gunners[i].Clear();
        }
    }
}
