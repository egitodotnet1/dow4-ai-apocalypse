using System;
using static System.MathF;

namespace Princeps.Sunreach;

// Local troop-control simulation on a moving coordinate frame. +1 Guard, -1 Orks.
// Occupancy is submitted once per living actor per step, only on the correct floor.
internal sealed class ControlPoint
{
    internal readonly int Id;
    internal bool Power=>Id==4;
    internal int Flag {get;private set;}
    internal float Bar {get;private set;}
    internal int Guard {get;private set;}
    internal int Ork {get;private set;}
    internal bool Contested=>Guard>0&&Ork>0;
    internal float LastChange {get;private set;}
    internal int Captures {get;private set;}
    internal int Neutralised {get;private set;}
    internal bool Safe(int side)=>Flag==side && !Contested && side*Bar>.999f &&
                                   (side>0?Ork:Guard)==0;
    internal int Teams=>Guard+Ork;
    internal ControlPoint(int id)=>Id=id;

    internal void Clear()
    {
        Guard=0;Ork=0;
    }

    internal void Touch(int team)
    {
        if(team==1)Guard++;
        else if(team==-1)Ork++;
        else throw new ArgumentException("Unknown force");
    }

    internal void Advance(float dt,float clock)
    {
        if(Contested)return;
        int owner=Guard>0?1:Ork>0?-1:0;
        float rate=1/(Power?12:9.5f);
        if(owner==0)
        {
            Bar+=Math.Clamp(Flag-Bar,-dt*.048f,dt*.048f);
            return;
        }
        rate*=1+.295f*Min(3,Teams-1);
        if(owner*Bar<0)rate*=1.28f;
        Bar=Math.Clamp(Bar+dt*rate*owner,-1,1);
        if(Flag!=0 && Bar*Flag<=0)
        {
            Flag=0;
            Neutralised++;
            LastChange=clock;
        }
        if(Flag!=owner && owner*Bar>=1)
        {
            Flag=owner;
            Captures++;
            LastChange=clock;
        }
    }
}

internal enum Outcome { Open, Guard, Orks, Draw }

internal sealed class Contest
{
    internal const int Start=900;
    internal Stations Land {get;set;}
    internal int FieldLead=>Land==null?0:Land.West-Land.East;
    internal const float Duration=1620;
    internal readonly ControlPoint[] Sites={new(0),new(1),new(2),new(3),new(4)};
    double elapsed;
    internal float Clock=>(float)elapsed;
    internal float Remaining=>Max(0,Duration-Clock);
    internal int West {get;private set;}=Start;
    internal int East {get;private set;}=Start;
    internal int Blue {get;private set;}
    internal int Orange {get;private set;}
    internal Outcome Result {get;private set;}
    internal float FinalTime {get;private set;}
    internal int Energy=>Sites[4].Flag;
    internal bool Powered(int team)=>Sites[4].Safe(team);
    internal float Reinforce(int team)=>Powered(team)?14:21;
    internal int Score(int team)=>team>0?West:East;
    internal int Losses(int team)=>team>0?westLosses:eastLosses;
    internal float Pressure(int team)=>team>0?westPressure:eastPressure;
    int westLosses,eastLosses;
    float westPressure,eastPressure;

    internal void Begin()
    {
        foreach(var point in Sites)point.Clear();
    }

    // Count the eventual loss rather than the initial wound. The game may revive
    // an incapacitated model or let it finish an extraction while injured.
    internal void Loss(int team,int amount=1)
    {
        if(Result!=Outcome.Open||amount<=0)return;
        if(team==1)westLosses+=Math.Min(amount,Start);
        else if(team==-1)eastLosses+=Math.Min(amount,Start);
        else throw new ArgumentException("Unknown force");
    }

    internal void Advance(float dt)
    {
        if(Result!=Outcome.Open)return;
        if(!float.IsFinite(dt)||dt<0||dt>.251f)throw new ArgumentOutOfRangeException(nameof(dt));
        dt=Min(dt,Remaining);
        elapsed=Math.Min(Duration,elapsed+dt);
        int a=0,b=0;
        foreach(var point in Sites)
        {
            point.Advance(dt,Clock);
            if(point.Power||point.Contested)continue;
            if(point.Flag>0)a++;
            if(point.Flag<0)b++;
        }
        Blue=a;Orange=b;
        Land?.Advance(dt,Clock);
        // The Titan has four scoring positions. Each ground point carries
        // one share of the same ticket pool. The energy relay only changes reserves.
        int lead=a-b+FieldLead;
        float drain=Abs(lead) switch {0=>0,1=>.165f,2=>.32f,3=>.519f,4=>.77f,
            var n=>.77f+(n-4)*.099f};
        if(lead<0)westPressure+=dt*drain;
        if(lead>0)eastPressure+=dt*drain;
        West=Math.Max(0,Start-westLosses-(int)westPressure);
        East=Math.Max(0,Start-eastLosses-(int)eastPressure);
        if(West==0||East==0||Remaining<=0)
        {
            Result=West==East?Outcome.Draw:West>East?Outcome.Guard:Outcome.Orks;
            FinalTime=Clock;
        }
    }
}
