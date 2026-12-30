using System;
using System.Numerics;
using Princeps.Transit;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// The section leader returns an assignment. The person has to get there on
// the same connected floor with the same magazine, wounds and reaction rules.
internal interface IWatchOrders
{
    void Arrange(Boarders section,int owner,int threatMask);
    int Detail(Marine soldier);
}

internal sealed class SkyDetail : IWatchOrders
{
    readonly AirSection west=new(),east=new();
    internal int Calls,Contested,GuardSteps,OrkSteps,FullPairs,HighWater;

    public void Arrange(Boarders roster,int owner,int threatened)
    {
        int westCount=Offer(west,roster,1,owner,threatened);
        int eastCount=Offer(east,roster,-1,owner,threatened);
        if(westCount+eastCount==0)return;
        if(threatened!=0)Contested++;
        Calls++;
        GuardSteps+=westCount;
        OrkSteps+=eastCount;
        if(westCount+eastCount==4)FullPairs++;
        HighWater=Math.Max(HighWater,westCount+eastCount);
    }

    static int Offer(AirSection section,Boarders roster,int side,int owner,int pressure)
    {
        section.Begin(roster.Time,CommandGun.Sites(roster.Match),side,pressure,owner==side?15:0);
        if(side==owner)
        {
            foreach(var m in roster.Roster)
            {
                if(!m.OnBoard||m.Player||m.Side!=side)continue;
                bool able=roster.Available(m,side)&&!roster.LastSentry(m);
                int nearest=-1;
                int lanes=able?roster.WalksFor(m,out nearest):0;
                section.Offer(m.Slot,m.Life,true,roster.Busy(m),able,lanes,nearest);
            }
        }
        return section.Resolve();
    }
    public int Detail(Marine m)=>(m.Side>0?west:east).Post(m.Slot);
}

internal sealed partial class Boarders
{
    internal IWatchOrders SkyOrders {get;set;}
    internal int Detailed,ReachedWatch,Relieved,ThreatTurns;
    internal int Watching(int side)
    {
        int n=0;
        foreach(var m in Roster)if(m.Side==side&&m.OnBoard&&m.AtWatch)n++;
        return n;
    }

    internal bool Busy(Marine m)=>m.Focus>=0||Time-m.LastHit<1.65f;
    internal bool Available(Marine m,int side)=>m.Side==side&&m.OnBoard&&!m.Player&&
        !m.Recalled&&Time-m.LandedAt>.56f&&m.OffDuty<=Time&&!Busy(m);

    internal bool LastSentry(Marine m)
    {
        if(m.Watch>=0)return false;
        int post=Point(m.Feet,m.Cell);
        if((uint)post>=PostCount)return false;
        var p=Match.Sites[post];
        if(!p.Safe(m.Side)||(m.Side>0?p.Guard:p.Ork)<2)return true;
        // Two volunteers shouldn't both be able to leave the same flag in a tick.
        foreach(var mate in Roster)
        {
            if(mate.Side!=m.Side||!mate.OnBoard||mate.Player||mate.Recalled||
               mate.Watch>=0||mate.Slot>=m.Slot)continue;
            if(Point(mate.Feet,mate.Cell)==post)return false;
        }
        return true;
    }

    internal int WalksFor(Marine m,out int preferred)
    {
        preferred=-1;
        if(!Routes.HasWatch||!m.OnBoard)return 0;
        int mask=0;
        float best=float.PositiveInfinity;
        for(int i=0;i<Atlas.Perches;i++)
        {
            int path=Atlas.Stations+i;
            float length=Routes.Range(path,m.Cell);
            if(!float.IsFinite(length))continue;
            var floor=Routes.Center[path];
            if(!Open(m,floor,.10f))continue;
            mask|=1<<i;
            if(m.Watch==i)length=-1;
            if(length>=best)continue;
            preferred=i;
            best=length;
        }
        return mask;
    }

    // Use only public flag changes and real friendly reports of close fighting.
    internal int Alerts(int side)
    {
        int mask=0;
        for(int i=0;i<PostCount;i++)
        {
            var p=Match.Sites[i];
            if(p.Contested||p.Flag==side&&!p.Safe(side))mask|=1<<i;
        }
        foreach(var m in Roster)
        {
            if(!m.OnBoard||m.Side!=side||!Busy(m))continue;
            int near=-1;
            float distance=32;
            for(int i=0;i<PostCount;i++)
            {
                float gap=Routes.Range(i,m.Cell);
                if(gap<distance){distance=gap;near=i;}
            }
            if(near>=0)mask|=1<<near;
        }
        return mask;
    }

    void Relieve(Marine m)
    {
        if(m.Watch<0)return;
        if(Busy(m))ThreatTurns++;
        m.Watch=-1;
        m.LookUntil=0;
        m.AtWatch=m.Garrison=false;
        m.Post=-1;
        m.Reassign=Time;
        Relieved++;
    }

    void StandDown()
    {
        if(Detailed==Relieved)return;
        int owner=CommandGun.Sites(Match).Owner;
        foreach(var m in Roster)
            if(m.Watch>=0&&!Available(m,owner))Relieve(m);
    }

    void WatchOrders()
    {
        if(SkyOrders==null||!Routes.HasWatch)
        {
            if(Detailed!=Relieved)foreach(var m in Roster)Relieve(m);
            return;
        }
        int owner=CommandGun.Sites(Match).Owner;
        SkyOrders.Arrange(this,owner,owner==0?0:Alerts(owner));
        int claimed=0;
        foreach(var m in Roster)
        {
            m.LookUntil=Max(0,m.LookUntil-Step);
            int post=owner!=0&&Available(m,owner)?SkyOrders.Detail(m):-1;
            if((uint)post>=Atlas.Perches||(claimed&(1<<post))!=0)
            {
                Relieve(m);
                continue;
            }
            if(m.Watch!=post)
            {
                Relieve(m);
                if(LastSentry(m)||(WalksFor(m,out _)&1<<post)==0)continue;
                m.Garrison=false;
                m.Hold=0;
                m.Post=-1;
                m.Watch=post;
                Detailed++;
            }
            claimed|=1<<post;
        }
    }

    void MoveToWatch(Marine m)
    {
        int goal=Atlas.Stations+m.Watch;
        float gap=Routes.Range(goal,m.Cell);
        float pace=gap<.075f?0:Min(m.Side>0?5.25f:5.06f,Sqrt(25f*gap));
        m.Move+=Math.Clamp(pace-m.Move,-22*Step,15*Step);
        m.Post=goal;
        float moved=March(m,m.Move*Step);
        m.Post=-1;
        m.Blocked=pace>0&&moved<.012f?m.Blocked+Step:0;
        if(m.Blocked>=1.35f)
        {
            m.OffDuty=Time+3;
            Relieve(m);
            return;
        }
        if(!m.AtWatch&&m.Move<.1f&&DistanceSquared(m.Feet,Routes.Center[goal])<.12f*.12f)
        {
            m.AtWatch=true;
            ReachedWatch++;
        }
        if(moved>.001f)m.Face(m.Advance,Step);
        else if(m.AtWatch)m.Face(m.Tracking?m.SkyHeading:((m.Watch&1)==0?UnitX:-UnitX),Step);
    }
}
