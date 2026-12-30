using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// Distances, weapon reach and poses use physical metres in the moving cathedral frame.
// A slot belongs to the same section for the entire round, including between trips.
internal sealed class Marine
{
    internal readonly int Slot,Side,Pair;
    internal readonly bool Player;
    internal int Native;
    int incarnation;
    internal long NextLife=>((long)(incarnation+1)<<6)|(uint)(Slot+1);
    internal long Life=>((long)incarnation<<6)|(uint)(Slot+1);
    internal int Watch=-1;
    internal float LookUntil,OffDuty;
    internal Vector3 SkyHeading;
    internal readonly SkyHold Elevated=new();
    internal bool AtWatch;
    internal bool Tracking=>AtWatch&&Watch>=0&&Focus<0&&LookUntil>0&&OnBoard&&!Recalled;
    internal bool Loaded=>Reserve>0&&Cool<=0&&Reload<=0;
    internal Vector3 Feet,Previous,Look,Advance,FireTo;
    internal int Cell,Next,Post,Focus,Health,Reserve,Downs,Frags,Clips,Shots;
    internal float Move,Stride,Facing,Cool,Aim,Reload,Scan,Hold,Reassign,Born,Ready,Turn,Flash,LastHit;
    internal int LastSource=-1;
    internal bool Alive=>Health>0;
    internal bool OnBoard=>Alive&&Cell!=0;
    internal int Magazine=>Side>0?30:24;
    internal int Full=>Player?100:Side>0?105:135;
    internal float Radius=>Player?.30f:Side>0?.33f:.435f;
    internal float Height=>Player?PlayerHeight:Side>0?1.865f:2.25f;
    internal float PlayerHeight=1.82f;
    internal Vector3 Chest=>Feet+UnitY*(Height*.64f);
    internal Vector3 Sight=>Feet+UnitY*(Height*.824f);
    internal int Rounds=>Reserve;
    internal int Berth=>Side==1?5:6;
    internal bool Garrison,Recalled;
    internal float Passed,Blocked,PriorStride;
    internal float LandedAt=-100,ContactClock=-100;
    internal float Progress(float blend)=>PriorStride+(Stride-PriorStride)*Math.Clamp(blend,0,1);
    internal int Assignments;

    internal Marine(int slot,int team,int group,bool owner=false)
    {
        Slot=slot;
        Side=team;
        Pair=group;
        Player=owner;
        Focus=-1;
    }

    // A lost jumper has spent this identity even if the unit never got a
    // cell. Do not reuse the airborne life on a later invitation.
    internal void MissedLanding(long life)
    {
        if(Alive||NextLife!=life)throw new InvalidOperationException("Stale jumper");
        incarnation++;
        LastHit=-100;
        ContactClock=LandedAt=-100;
    }

    internal void Join(int cell,Vector3 pos,float now,int native)
    {
        incarnation++;
        LandedAt=ContactClock=-100;
        Watch=-1;AtWatch=false;LookUntil=OffDuty=0;SkyHeading=Zero;
        Elevated.Lower(0,true);
        Cell=cell;Next=0;Feet=Previous=pos;Post=-1;PriorStride=0;
        Health=Full;Reserve=Magazine;
        Recalled=false;
        Native=native;
        Focus=LastSource=-1;Move=Stride=Cool=Reload=Aim=Scan=Hold=Reassign=Turn=Flash=Blocked=0;
        LastHit=-1000;Born=now;Ready=0;Garrison=false;
        Look=Advance=UnitZ;
        Facing=0;
    }

    internal void Face(Vector3 towards,float dt)
    {
        if(towards.LengthSquared()<1e-8f)return;
        Look=Normalize(towards);
        float desired=Atan2(Look.X,Look.Z);
        float delta=IEEERemainder(desired-Facing,2*PI);
        Facing=IEEERemainder(Facing+Math.Clamp(delta,-7.5f*dt,7.5f*dt),2*PI);
    }

    internal Vector3 Show(float blend)=>Lerp(Previous,Feet,Math.Clamp(blend,0,1));
}

internal readonly record struct Impact(int Gunner,int Victim,int Points,Vector3 From,Vector3 To,bool Down);

internal sealed partial class Boarders
{
    internal const float Step=.05f;
    internal const int Regular=8;
    internal const int Pairs=5;
    internal const int Capacity=Pairs*2;
    internal const int Slots=Capacity*2+1;
    internal readonly Marine[] Roster=new Marine[Slots];
    internal readonly Contest Match=new();
    internal readonly Atlas Routes;
    internal readonly Screen Shell;
    internal Marine Owner=>Roster[Slots-1];
    internal int HitCount,FriendlyStops,HardStops,Missed,Signals;
    internal float Blend=1;
    internal int StepIndex {get;private set;}
    internal float Time=>Match.Clock;
    internal Action<Impact> Report {get;set;}
    readonly int[] pressure=new int[2*Atlas.Controls];
    readonly int[] pending=new int[Slots];
    readonly int[] killer=new int[Slots];
    readonly Vector3[] wound=new Vector3[Slots];
    double backlog;
    internal float VisualTime=>Time+(float)backlog;
    uint rng;

    internal Boarders(Atlas chart,Screen hull,int seed=517)
    {
        Routes=chart;
        Shell=hull;
        rng=(uint)seed|1u;
        for(int i=0;i<Slots-1;i++)Roster[i]=new Marine(i,(i&1)==0?1:-1,i/4);
        Roster[^1]=new Marine(Slots-1,1,-1,true);
    }

    float Draw()
    {
        rng^=rng<<13;
        rng^=rng>>17;
        rng^=rng<<5;
        return (rng>>8)*(1f/16777216f);
    }

    internal int Count(int side)
    {
        int n=0;
        foreach(var m in Roster)if(m.Side==side&&m.OnBoard&&!m.Player)n++;
        return n;
    }

    internal Marine Standby(int side)
    {
        if(Match.Result!=Outcome.Open)return null;
        foreach(var m in Roster)
            if(!m.Player&&m.Slot<Regular*2&&!m.Alive&&m.Side==side&&Time>=m.Ready)return m;
        return null;
    }

    internal int Locate(Vector3 p,float slack=.18f)
    {
        var q=p/Footways.Scale;
        return Routes.Floor.Near(Footways.Pixel(q.X),Footways.Pixel(q.Z),q.Y,slack/Footways.Scale);
    }

    // Registration never teleports the camera or brings a dead rider back to life.
    internal void Rider(bool aboard,Vector3 feet,float height,int health,int native)
    {
        if(!aboard||health<=0||Match.Result!=Outcome.Open)
        {
            Owner.Cell=0;
            Owner.Health=0;
            return;
        }
        int id=Locate(feet,.8f);
        if(!Owner.Alive)Owner.Join(id,feet,Time,native);
        Owner.Previous=Owner.Feet;
        Owner.Feet=feet;
        Owner.Cell=id;
        Owner.PlayerHeight=Math.Clamp(height,.8f,2.55f);
        Owner.Health=Math.Min(health,Owner.Health);
    }

    bool Open(Marine m,Vector3 at,float pad)
    {
        foreach(var other in Roster)
        {
            if(m==other||!other.OnBoard)continue;
            Vector3 off=other.Feet-at;
            if(off.Y>=m.Height||off.Y<=-other.Height)continue;
            float minimum=m.Radius+other.Radius+pad;
            if(off.X*off.X+off.Z*off.Z<minimum*minimum)return false;
        }
        return true;
    }

    internal bool Enter(Marine m,int origin,int native=0,int threshold=0)
    {
        if(m==null||m.Player||m.Alive||m.Ready>Time||Match.Result!=Outcome.Open)return false;
        if(origin!=m.Berth)
        {
            if(origin<0||origin>=Atlas.Controls||!Match.Sites[origin].Safe(m.Side))return false;
            foreach(var enemy in Roster)
                if(enemy.OnBoard&&enemy.Side!=m.Side&&DistanceSquared(enemy.Feet,Routes.Center[origin])<144)return false;
        }
        int cell=Routes.At[origin];
        if(threshold!=0)
        {
            if(origin!=m.Berth||(uint)threshold>=Routes.Fit.Length||Routes.Fit[threshold]!=255||
                Routes.Range(origin,threshold)>2.35f)return false;
            cell=threshold;
        }
        Vector3 foot=Routes.Floor[cell].Position*Footways.Scale;
        if(!Open(m,foot,.12f))return false;
        m.Join(cell,foot,Time,native);
        return true;
    }

    internal int Point(Vector3 feet,int cell)
    {
        if(cell<=0)return -1;
        for(int i=0;i<Atlas.Controls;i++)
        {
            Vector3 delta=feet-Routes.Center[i];
            float range=i==4?3.1f:4.15f;
            if(Abs(delta.Y)>.97f||delta.LengthSquared()>range*range)continue;
            // The user can stand in tight places outside the all-species route grid.
            // Even a close cell behind a closed door may not touch this objective.
            if(Routes.Range(i,cell)>range*1.36f)
            {
                float d=delta.Length();
                if(d>.05f&&Shell.Trace(feet+UnitY,-delta/d,d,.028f)<d-.02f)continue;
            }
            return i;
        }
        return -1;
    }

    internal void Tick(float seconds)
    {
        if(seconds<0||!float.IsFinite(seconds)||seconds>.401f)throw new ArgumentOutOfRangeException(nameof(seconds));
        if(Match.Result!=Outcome.Open)return;
        backlog+=seconds;
        while(backlog+1e-8>=.05 && Match.Result==Outcome.Open)
        {
            backlog-=.05;
            MoveSquads();
            Fight();
            Match.Begin();
            foreach(var m in Roster)
            {
                if(!m.OnBoard)continue;
                int point=Point(m.Feet,m.Cell);
                if(point>=0)Match.Sites[point].Touch(m.Side);
            }
            foreach(var site in Match.Sites)if(site.Contested)Signals++;
            Match.Advance(Step);
            StandDown();
            StepIndex++;
        }
        Blend=Math.Clamp((float)(backlog*20),0,1);
    }
}
