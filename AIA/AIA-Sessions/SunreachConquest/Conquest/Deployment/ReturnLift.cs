using System;
using System.Numerics;
using Princeps.Transit;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

internal sealed partial class Boarders
{
    internal Airlift GuardRamp;
    // Reuse the seven measured distance fields and the regular collision
    // tests. A berth isn't a capture point, so never count it as an objective.
    void Withdraw(Marine m)
    {
        m.Garrison=false;
        m.Post=m.Berth;
        float d=Routes.Range(m.Berth,m.Cell);
        float pace=d<.12f?0:Min(5.25f,Sqrt(26*d));
        m.Move+=Math.Clamp(pace-m.Move,-22*Step,15*Step);
        float went=March(m,m.Move*Step);
        m.Post=-1;
        m.Blocked=went<.012f&&pace>0?m.Blocked+Step:0;
        if(went>.001f)m.Face(m.Advance,Step);
    }
}

internal enum Backhaul { Idle, Rally, Boarding, Aboard, Disembarking, Apron }

internal sealed partial class Airlift
{
    internal Backhaul Return {get;private set;}
    internal bool Recovering=>Return!=Backhaul.Idle;
    internal float BoardingError {get;private set;}
    internal int LastParty {get;private set;}
    float nextRunner;

    internal bool CanCollect=>Guard&&!Held&&Count==0&&!Recovering&&!Ship.Manual&&
        !unloading&&Field.Match.Result==Outcome.Open;

    internal bool Recall(ReadOnlySpan<int> members)
    {
        if(!CanCollect||members.Length<1||members.Length>Seats.Length)return false;
        int taken=0;
        foreach(var m in Field.Roster)
        {
            if(m.Player||!m.OnBoard||m.Native<=0||m.Side!=Side)continue;
            int j=members.IndexOf(m.Native);
            if(j<0||(taken&(1<<j))!=0)return false;
            taken|=1<<j;
        }
        if(taken!=(1<<members.Length)-1)return false;
        foreach(var m in Field.Roster)
        {
            if(!m.Player&&m.OnBoard&&m.Native>0&&m.Side==Side)m.Recalled=true;
        }
        LastParty=last=members.Length;
        BoardingError=nextRunner=0;
        Return=Backhaul.Rally;
        return true;
    }

    internal int ToCollect
    {
        get
        {
            int n=0;
            foreach(var m in Field.Roster)
                if(m.Recalled&&m.OnBoard)n++;
            return n;
        }
    }

    // The ramp and the boarding street use different moving coordinate frames.
    // Keep one physical clearance for neighbours who straddle that boundary.
    static bool Nearer(Vector3 from,Vector3 to,Vector3 other,float width)
    {
        if(Abs(to.Y-other.Y)>1.65f)return false;
        from.Y=to.Y=other.Y=0;
        float d=DistanceSquared(to,other);
        return d<width*width&&d<DistanceSquared(from,other)-.000001f;
    }

    internal bool Queued(Marine unit,Vector3 at)
    {
        if(!Recovering||DistanceSquared(at,Ship.Berth.Toe)>42)return false;
        if(unit.Recalled)
        {
            // Keep the projected ramp clear even before the ship touches
            // down. A waiting soldier cannot stand under the lowering panel.
            var goal=Ship.Berth.ToShip(at);
            if(Abs(goal.X)<2.05f&&goal.Z>Cabin.Toe-.42f)
            {
                var from=Ship.Berth.ToShip(unit.Feet);
                if(from.Z<=Cabin.Toe-.42f||goal.Z>=from.Z-.0001f&&
                    Abs(goal.X)<=Abs(from.X)+.0001f)return true;
            }
        }
        if(Return!=Backhaul.Boarding||!Ship.High||!Ship.Boardable)return false;
        foreach(var q in Seats)if(q.Present&&q.Feet.Z<Cabin.Toe+1.24f&&
            Nearer(unit.Feet,at,Ship.Berth.ToDeck(q.Feet),unit.Radius+.369f))return true;
        return false;
    }

    bool OnBridge(Vector3 from,Vector3 to)
    {
        if(Return!=Backhaul.Boarding||!Ship.High||!Ship.Boardable||
            to.Z>Cabin.Toe+1.24f)return false;
        var foot=Ship.Berth.ToDeck(from);
        var dest=Ship.Berth.ToDeck(to);
        foreach(var m in Field.Roster)if(m.OnBoard&&
            Nearer(foot,dest,m.Feet,m.Radius+.369f))return true;
        return false;
    }

    // A late ferry finds the squad already gathered around the street
    // marker. Their bodies can occupy its perimeter while leaving the centre
    // unreachable. Admit the frontmost person who can step onto the ramp.
    // Wait for that stride before splitting the next pair into seat lanes.
    void WalkOn(Journey player)
    {
        if(Field.Time<nextRunner||Count>=last)return;
        for(int i=0;i<Count;i++)
            if(Seats[i].Present&&Seats[i].Feet.Z<Cabin.Toe+1.14f)return;
        int slot=Count;
        var q=Seats[slot];
        if(q.Present)throw new InvalidOperationException("Occupied return seat");
        Marine chosen=null;
        Vector3 closest=default;
        float best=float.MaxValue;
        foreach(var m in Field.Roster)
        {
            if(!m.OnBoard||!m.Recalled||m.Native<=0||m.Side!=Side||
               Field.Routes.Range(m.Berth,m.Cell)>1.22f)continue;
            var p=Ship.Berth.ToShip(m.Feet);
            if(Abs(p.X)>1.04f||Abs(p.Y)>.07f||p.Z>Cabin.Toe+.02f||p.Z<Cabin.Toe-2.25f)continue;
            if(!Free(q,p,player)||OnBridge(p,Lerp(p,new Vector3((slot%2==0?-1:1)*.963f,Floor,Hinge),.03f)))continue;
            float cost=Cabin.Toe-p.Z+.06f*Abs(p.X-RampFile.Lane(slot).X);
            if(cost<best){best=cost;chosen=m;closest=p;}
        }
        if(chosen==null)return;
        q.Exit=null;
        q.Feet=closest;
        q.Unit=chosen;
        q.Member=chosen.Native;
        q.Stride=chosen.Stride;
        q.Speed=Min(chosen.Move,3.8f);
        q.Angle=IEEERemainder(chosen.Facing-PI,2*PI);
        q.Wake=0;
        q.OnApron=false;
        q.Phase=TransferStage.Boarding;
        Count++;
        nextRunner=Field.Time+.59f;
        BoardingError=Max(BoardingError,Distance(chosen.Feet,Ship.Berth.ToDeck(q.Feet)));
        chosen.Cell=chosen.Next=chosen.Native=0;
        chosen.Recalled=false;
    }

    // The rear pair gets out first and walks furthest from the toe.
    static Vector3 Drop(int row)=>new((row%2==0?-1:1)*1.93f,0,Cabin.Toe-3.95f-1.23f*(row/2));

    void Recover(float dt,Journey rider,FlightStick keys)
    {
        bool occupied=rider?.Inside==true;
        int waiting=ToCollect;
        if(waiting==0&&Count==0)
        {
            Return=Backhaul.Idle;
            NextWave=Field.Time+Field.Match.Reinforce(Side);
            return;
        }
        if(Return==Backhaul.Rally)
        {
            if(WillBoard&&!Ship.Manual)Ship.Call();
            if(Ship.High&&Ship.Boardable&&Ship.Phase==Voyage.Unload)Return=Backhaul.Boarding;
        }
        if(Return==Backhaul.Boarding)
        {
            if(Ship.High&&Ship.Boardable)WalkOn(rider);
            waiting=ToCollect;
            if(waiting==0&&Count==Seated)Return=Backhaul.Aboard;
        }
        if(Return==Backhaul.Aboard&&WillBoard)
        {
            Return=Backhaul.Disembarking;
            unloading=true;since=0;
            PlanReturn(occupied);
        }
        since+=dt;
        int outCount=0;
        bool walking=false;
        for(int i=0;i<Seats.Length;i++)
        {
            var q=Seats[unloading?Seats.Length-1-i:i];
            if(!q.Present)continue;
            if(Return!=Backhaul.Apron)Person(q,dt,rider);
            if(q.Phase==TransferStage.Gate&&(q.Exit==null||q.Exit.Last)&&
               DistanceSquared(q.Feet,q.Exit?.Goal??Drop(q.Row))<.00004f)
            {
                q.Speed=0;
                outCount++;
            }
            walking|=q.Walking;
            for(int j=0;j<q.Row;j++)if(Seats[j].Present)
                WorstGap=Min(WorstGap,Distance(q.Feet,Seats[j].Feet));
        }
        if(outCount==Count&&Count>0&&Return==Backhaul.Disembarking)Return=Backhaul.Apron;
        bool hold=walking||Return is Backhaul.Boarding or Backhaul.Disembarking or Backhaul.Apron||
            occupied&&rider.InTail;
        rampTimer=hold?.13f:Max(0,rampTimer-dt);
        if(Ship.Manual&&Ship.Air.Landed&&rampTimer>0)keys=keys with{Lift=0};
        Ship.Tick(dt,World,Count+(occupied?1:0),rampTimer>0,occupied&&rider.InHatch,
            keys,!hold,Return==Backhaul.Aboard);
    }

    internal bool AtApron(ReadOnlySpan<int> members)
    {
        if(Return!=Backhaul.Apron||Count!=members.Length||!WillBoard)return false;
        int seen=0;
        foreach(var q in Seats)if(q.Present)
        {
            int j=members.IndexOf(q.Member);
            if(j<0||(seen&(1<<j))!=0)return false;
            seen|=1<<j;
        }
        return seen==(1<<Count)-1;
    }

    // The reserve can take a native tick to become visible. Keep the ferry
    // and the exact manifest in place until the original squad is active.
    internal bool ReleaseParty(ReadOnlySpan<int> members)
    {
        if(!AtApron(members))return false;
        foreach(var q in Seats)if(q.Present)
        {
            var m=q.Unit;
            m.Health=0;m.Native=0;m.Ready=Field.Time+Field.Match.Reinforce(Side);
            m.LastHit=-1000;
            q.Unit=null;q.Member=0;q.Speed=0;q.Exit=null;
        }
        Count=0;
        muster=null;
        unloading=false;
        Return=Backhaul.Idle;
        NextWave=Field.Time+Field.Match.Reinforce(Side);
        return true;
    }
}
