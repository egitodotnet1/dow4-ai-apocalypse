using System;
using System.Numerics;
using Princeps.Transit;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// A manifest slot is separate from a combatant. Going up the ramp never puts a
// second shooter on the objective. The aft toe and the first survey cell are
// distinct points, including during a tight turn of the ship.
internal enum TransferStage { Waiting, Boarding, Riding, Leaving, Gate }
internal sealed class Passenger
{
    internal readonly int Row;
    internal Marine Unit;
    internal ApronExit Exit;
    internal int Member;
    internal bool OnApron;
    internal TransferStage Phase;
    internal Vector3 Feet;
    internal float Wake,Stride,Angle,Speed;
    internal bool Present=>Unit!=null;
    internal bool Arrived=>Phase==TransferStage.Riding;
    internal bool Walking=>Present&&Phase!=TransferStage.Waiting&&Phase!=TransferStage.Riding;
    internal Passenger(int row)=>Row=row;
}

internal sealed partial class Airlift
{
    internal readonly int Side;
    internal readonly Passenger[] Seats;
    internal readonly Ferry Ship;
    internal readonly Boarders Field;
    internal readonly Traffic World;
    readonly int[] exitCell=new int[2];
    readonly Vector3[] disembark=new Vector3[2];
    internal bool Guard=>Side>0;
    internal float Floor=>Guard?Cabin.Floor:1;
    internal float Hinge=>Guard?Cabin.Hinge:-6;
    internal int Count,Trips,Entered,Delivered;
    internal float NextWave,TopDiscontinuity,WorstGap=99;
    internal float MaxStep,Delayed;
    internal float Speed=>new Vector2(Ship.Air.Velocity.X,Ship.Air.Velocity.Z).Length();
    internal bool WillBoard=>(Ship.Phase==Voyage.Boarding||Ship.Manual)&&Ship.Boardable&&!Ship.High&&
                             DistanceSquared(Ship.Air.Feet,Ship.Home.Feet)<1;
    float since,rampTimer;
    int last;
    bool unloading;
    int holder=-1;
    internal int Expected {get;private set;}
    internal int Seated
    {
        get
        {
            int present=0;
            foreach(var seat in Seats)if(seat.Present&&seat.Arrived)present++;
            return present;
        }
    }
    float validThrough;
    internal bool Held=>holder>=0&&Field.Time<validThrough;

    internal Airlift(int side,Ferry service,Boarders field,Traffic world,float delay)
    {
        Seats=new Passenger[side>0?Boarders.Capacity:Boarders.Regular];
        for(int i=0;i<Seats.Length;i++)Seats[i]=new Passenger(i);
        Side=side;Ship=service;Field=field;World=world;
        if(Guard)field.GuardRamp=this;
        NextWave=delay;
        // Touch down in two surveyed lanes. Converging on a single midpoint
        // let a soldier and the rider each block the other's last step.
        for(int i=0;i<2;i++)
        {
            float sign=2*i-1;
            var aim=Ship.Berth.ToDeck(new Vector3(sign*.971f,0,Cabin.Toe-.74f));
            int id=Field.Routes.Pick(aim,.37f);
            if(id==0)throw new InvalidOperationException("Berth path unavailable "+side+"/"+i);
            exitCell[i]=id;
            var chosen=Ship.Berth.ToShip(Field.Routes.Floor[id].Position*Footways.Scale);
            if(sign*chosen.X<.809f||Abs(chosen.Y)>.016f||Field.Routes.Range(Guard?5:6,id)>2.35f)
                throw new InvalidOperationException("Narrow egress "+side+" "+chosen);
            disembark[i]=chosen;
        }
    }

    internal Vector3 Seat(int i)
    {
        int row=i/2;
        float x=(i%2==0?-1:1)*(Guard?1.206f:1.33f);
        // Two additional handholds, forward of the side hatches. Keep the
        // existing eight pack stations and fill the two files from the nose.
        bool extra=Guard&&last>Boarders.Regular;
        float z=!Guard ? row switch {0=>3.66f,1=>2.12f,2=>-2.67f,_=>-4.61f}
            : extra&&row==2 ? 1.06f : Cabin.Seat(3-row+(extra&&row>2?1:0)).Z;
        return new Vector3(x,Floor,z);
    }

    internal float Level(float z)=>Floor*Math.Clamp((z-Cabin.Toe)/(Hinge-Cabin.Toe),0,1);

    // A living squad on its way from HQ has exclusive use of the ramp.
    // A missed rendezvous cannot strand the ferry indefinitely.
    internal bool HoldFor(int entity,int count)
    {
        if(entity<0||Held&&holder!=entity||Ship.Manual||!CanCarry(count))return false;
        holder=entity;
        Expected=count;
        validThrough=Field.Time+76;
        return true;
    }

    internal void Release(int entity)
    {
        if(entity==holder)holder=-1;
    }

    internal bool Invite(int maximum)=>!Held&&Embark(maximum,default);

    internal bool CanCarry(int count)
    {
        if(Recovering||!Guard||count<1||count>Seats.Length||Count!=0||!WillBoard||
           Field.Match.Result!=Outcome.Open)return false;
        int free=0;
        foreach(var m in Field.Roster)
            if(m.Side==Side&&!m.Player&&!m.Alive&&m.Ready<=Field.Time)free++;
        return free>=count;
    }

    internal bool TakeFormation(ReadOnlySpan<int> soldiers,int entity)
    {
        if(!Held||entity!=holder||!CanCarry(soldiers.Length))return false;
        for(int i=0;i<soldiers.Length;i++)
            if(soldiers[i]<=0||soldiers[..i].Contains(soldiers[i]))return false;
        if(!Embark(soldiers.Length,soldiers))return false;
        Release(entity);
        return true;
    }

    internal bool TakeFormation(RampFile file)
    {
        if(file==null||!file.SameRamp(Ship)||!TakeFormation(file.Members,file.Entity))return false;
        muster=file;
        for(int i=0;i<Count;i++)
        {
            var seat=Seats[i];
            seat.Feet=file.Feet[i];
            seat.Wake=file.Delays[i];
            seat.OnApron=true;
            var delta=RampFile.Lane(i)-seat.Feet;
            seat.Angle=Atan2(delta.X,delta.Z);
        }
        return true;
    }

    bool Embark(int maximum,ReadOnlySpan<int> soldiers)
    {
        if(Count!=0||!WillBoard||Field.Match.Result!=Outcome.Open)return false;
        int n=0;
        foreach(var m in Field.Roster)
        {
            if(n>=Math.Min(Seats.Length,maximum))break;
            if(soldiers.IsEmpty&&m.Slot>=2*Boarders.Regular)continue;
            if(m.Side!=Side||m.Player||m.Alive||m.Ready>Field.Time)continue;
            var chair=Seats[n];
            chair.Unit=m;
            chair.OnApron=false;
            chair.Exit=null;
            chair.Member=soldiers.IsEmpty?0:soldiers[n];
            chair.Feet=new Vector3((n%2==0?-.98f:.98f),0,Cabin.Toe-1.48f-1.29f*(n/2));
            chair.Stride=chair.Speed=chair.Angle=0;
            chair.Wake=.4f+.43f*n;
            chair.Phase=TransferStage.Waiting;
            n++;
        }
        if(n==0)return false;
        since=0;
        Count=n;
        Entered+=n;
        last=n;
        unloading=false;
        PlanDrop(soldiers.IsEmpty);
        return true;
    }

    bool Free(Passenger seat,Vector3 p,Journey user)
    {
        if(seat.Present&&OnBridge(seat.Feet,p))return false;
        if(user!=null&&!user.Dead)
        {
            var offset=p-Ship.In(user.Feet);
            if(Abs(offset.Y)<1.68f&&offset.LengthSquared()<.713f*.713f)
            {
                var d=seat.Feet-Ship.In(user.Feet);
                if(!seat.Present||d.LengthSquared()>offset.LengthSquared())return false;
            }
        }
        foreach(var mate in Seats)
        {
            if(!mate.Present||mate==seat)continue;
            float min=Guard?.713f:.917f;
            if(DistanceSquared(mate.Feet,p)<min*min)return false;
        }
        return true;
    }

    void StepToward(Passenger q,Vector3 goal,float dt,Journey player)
    {
        var before=q.Feet;
        var delta=goal-before;
        float length=delta.Length();
        if(length<.001f){q.Speed=0;return;}
        float speed=Min(3.84f,Min(q.Speed+dt*17,Sqrt(30*length)));
        float moved=Min(speed*dt,length);
        var point=before+delta*(moved/length);
        point.Y=Level(point.Z);
        if(!Free(q,point,player))
        {
            q.Speed=0;
            Delayed+=dt;
            return;
        }
        q.Speed=speed;
        q.Feet=point;
        float distance=Distance(before,point);
        q.Stride+=distance;
        MaxStep=Max(MaxStep,distance);
    }

    void Person(Passenger q,float dt,Journey player)
    {
        if(q.Phase==TransferStage.Waiting)
        {
            if(since<q.Wake)return;
            q.Phase=TransferStage.Boarding;
        }
        int sign=q.Row%2==0?-1:1;
        var seat=Seat(q.Row);
        if(q.Phase==TransferStage.Riding&&unloading&&since>=q.Wake)q.Phase=TransferStage.Leaving;
        bool inbound=q.Phase==TransferStage.Boarding;
        if(inbound&&q.OnApron)
        {
            if(!WillBoard)return;
            var lane=RampFile.Lane(q.Row);
            StepToward(q,lane,dt,player);
            if(DistanceSquared(q.Feet,lane)<.0001f)q.OnApron=false;
            return;
        }
        float wanted=inbound?0:q.Phase==TransferStage.Riding?(-sign*1.26f):(-sign*PI);
        if(!(Recovering&&q.Phase==TransferStage.Gate))
            q.Angle+=Math.Clamp(IEEERemainder(wanted-q.Angle,2*PI),-dt*6.5f,dt*6.5f);
        if(inbound)
        {
            if(!WillBoard&&!(Recovering&&Ship.High&&Ship.Boardable))return;
            var dest=q.Feet.Z<Hinge-.005f?new Vector3(sign*.963f,Floor,Hinge):seat;
            StepToward(q,dest,dt,player);
            if(DistanceSquared(q.Feet,seat)<.0001f){q.Phase=TransferStage.Riding;q.Speed=0;}
            return;
        }
        if(q.Phase==TransferStage.Riding||Ship.High==Recovering||!Ship.Boardable)return;
        if(q.Phase==TransferStage.Leaving)
        {
            Vector3 target=q.Feet.Z>Hinge+.004f?new Vector3(sign*.962f,Floor,Hinge):
                new Vector3(sign*.825f,0,Cabin.Toe);
            StepToward(q,target,dt,player);
            if(q.Feet.Z<Cabin.Toe+.003f)q.Phase=TransferStage.Gate;
            return;
        }
        var exitFoot=Recovering?(q.Exit?.Target??Drop(q.Row)):disembark[q.Row&1];
        var to=exitFoot-q.Feet;
        if(Recovering&&to.LengthSquared()>.002f)
        {
            float angle=Atan2(to.X,to.Z);
            q.Angle+=Math.Clamp(IEEERemainder(angle-q.Angle,2*PI),-dt*8,dt*8);
        }
        StepToward(q,exitFoot,dt,player);
        if(Recovering&&q.Exit!=null&&!q.Exit.Last&&DistanceSquared(q.Feet,exitFoot)<.0001f)
            q.Exit.Next++;
    }

    // The city has marched this frame. A parked hull inherits that frame in
    // Ship.Tick. Commit after the hull has caught up, before the infantry step.
    void Arrive(Passenger q)
    {
        var entry=disembark[q.Row&1];
        if(DistanceSquared(q.Feet,entry)>.0002f||!Field.Enter(q.Unit,q.Unit.Berth,q.Member,exitCell[q.Row&1]))return;
        float error=Distance(Ship.Out(q.Feet),Helipad.Out(Ship.Berth.Now,Ship.Berth.ToShip(q.Unit.Feet)));
        TopDiscontinuity=Max(TopDiscontinuity,error);
        q.Unit=null;q.Speed=0;q.Member=0;
        Delivered++;Count--;
        if(Count==0)
        {
            Trips++;
            unloading=false;
            NextWave=Field.Time+Field.Match.Reinforce(Side);
        }
    }

    internal void Tick(float dt,Journey rider=null,FlightStick keys=default,bool requested=false,bool scheduled=true)
    {
        if(dt<=0||!float.IsFinite(dt))return;
        if(Recovering)
        {
            Recover(dt,rider,keys);
            return;
        }
        bool riding=rider?.Inside==true;
        bool holding=Held&&WillBoard;
        if(scheduled&&!holding&&Count==0&&WillBoard&&!Ship.Manual&&(Field.Time>=NextWave||requested||riding))
        {
            if(!Invite(riding?6:8))NextWave=Field.Time+1.25f;
        }
        if(Ship.High&&Ship.Boardable&&Count>0&&!unloading&&Ship.Phase==Voyage.Unload)
        {
            unloading=true;since=0;
            // Give the player the wide centre before the closest pair steps out.
            foreach(var q in Seats)if(q.Present)q.Wake=(riding?1.15f:.16f)+(last-q.Row-1)*.53f;
        }
        since+=dt;
        bool all=!holding,tail=false;
        for(int i=0;i<Seats.Length;i++)
        {
            int k=unloading?Seats.Length-i-1:i;
            var q=Seats[k];
            if(!q.Present)continue;
            if(q!=staging)Person(q,dt,rider);
            if(!q.Present)continue;
            all&=q.Arrived;
            tail|=q.Walking;
            for(int j=0;j<k;j++)if(Seats[j].Present)WorstGap=Min(WorstGap,Distance(q.Feet,Seats[j].Feet));
        }
        // Keep the ramp latched down during the entire exit, including a blocked gate.
        bool interlock=tail||unloading||riding&&rider.InTail;
        if(interlock)rampTimer=.13f;
        else rampTimer=Max(0,rampTimer-dt);
        if(Ship.Manual&&(!all||interlock)&&Ship.Air.Landed)keys=keys with{Lift=0};
        bool hatch=InsertionOrder(dt);
        Ship.Tick(dt,World,Count+(riding?1:0),interlock||rampTimer>0,hatch||riding&&rider.InHatch,keys,all);
        InsertionStep(dt,rider);
        if(unloading&&Ship.High&&Ship.Boardable)
            for(int i=Seats.Length-1;i>=0;i--)
            {
                var q=Seats[i];
                if(q.Present&&q.Phase==TransferStage.Gate)Arrive(q);
            }
    }
}
