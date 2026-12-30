using System;
using System.Numerics;
using Princeps.Transit;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// One road and one clock. A crew can approach the common ramp while a second
// crew has the link. Only the admitted crew may leave its physical holding point.
internal sealed class Platoon
{
    internal readonly Squadron West,East;
    internal readonly Front Battle;
    internal readonly Sand Terrain;
    internal readonly Crossing Pass=new();
    internal float Time {get;private set;}
    internal float Separation {get;private set;}=float.PositiveInfinity;
    internal int Advances {get;private set;}
    internal Action<Squadron,Discharge> Fired {get;set;}
    internal GroundPassage Passage {get;set;}
    internal ShotPermission Permission {get;set;}
    internal Func<Squadron,MarkedTarget?> Acquire {get;set;}
    internal Action<Squadron> SetPose {get;set;}
    internal Func<Squadron,Vector3,Vector3,float,float,float> Blockers {get;set;}
    internal delegate bool GroundPassage(Squadron crew,Vector3 a,Vector3 b,float h,float r);
    internal delegate bool ShotPermission(Squadron crew,in Discharge shot,float reach);

    internal Platoon(Front front)
    {
        Battle=front;
        Terrain=front.Apron.Ground;
        West=new Squadron(this,1);
        East=new Squadron(this,-1);
    }

    internal void Start(float staging)
    {
        West.Spawn(staging);
        East.Spawn(staging);
    }

    internal Squadron Other(Squadron agent)=>agent==West?East:West;

    // A return from the crest uses the same centreline as an ascent.
    // Reserve the arm from the first departure until the opposite bay is
    // reached. The shorter common-ramp permit still separates both arms.
    static int Arm(int from,int to)
    {
        if(from==6||to==6)return from==6?to:from;
        if(from==11||to==11||from==SunreachRoads.West||to==SunreachRoads.West)return 11;
        if(from==12||to==12||from==SunreachRoads.East||to==SunreachRoads.East)return 12;
        return 0;
    }

    internal bool CanDepart(Squadron unit,int from,int to)
    {
        var other=Other(unit);
        if(!other.Active||other.Parked||other.Path==null)return true;
        return Arm(from,to)!=Arm(other.Path.From,other.Path.To);
    }

    internal void Tick(float dt,Drive manual=default)
    {
        if(!(dt>0)||!float.IsFinite(dt)||dt>.4f)throw new ArgumentOutOfRangeException(nameof(dt));
        int n=Math.Max(1,(int)Ceiling(dt*30));
        var keys=manual with{MouseYaw=manual.MouseYaw/n,MousePitch=manual.MousePitch/n};
        for(int i=0;i<n;i++)
        {
            float step=dt/n;
            Time+=step;
            Advances++;
            Pass.Assign(West,East,step);
            West.Tick(step,keys);
            East.Tick(step,default);
            if(West.Active&&East.Active)
                Separation=Min(Separation,Distance(West.Tank.State.Feet,East.Tank.State.Feet));
        }
    }
}

internal sealed class Crossing
{
    internal Squadron Owner {get;private set;}
    internal int Grants {get;private set;}
    internal int Releases {get;private set;}
    internal float Longest {get;private set;}

    internal void Assign(Squadron west,Squadron east,float dt)
    {
        if(Owner!=null&&(!Owner.Active||Owner.CanRelease))
        {
            Releases++;
            Owner=null;
        }
        west.Request(dt);
        east.Request(dt);
        if(Owner!=null)return;
        Squadron waiting=west.RequestAt<=east.RequestAt?west:east;
        if(!float.IsFinite(waiting.RequestAt))return;
        if(!waiting.Path.Admit(waiting.Tank,waiting.Crew))return;
        Owner=waiting;
        Longest=Max(Longest,waiting.Pool.Time-waiting.RequestAt);
        Grants++;
    }
}

// The gate and the vehicle are per crew. Driver, seat and firing range share
// the same chassis, fuelled position and reloading mechanisms.
internal sealed class Squadron : IFlightWorld,IRoad,IShotLane
{
    internal readonly Platoon Pool;
    internal readonly int Side;
    internal readonly Tank Tank;
    internal readonly ShotWorld Gate;
    internal readonly RoadCrew Crew=new();
    internal readonly RightOfWay CrossingWatch=new();
    internal readonly TankPassage Lane;
    internal ArmourApproach Path {get;private set;}
    internal int Destination=>Path.To;
    internal bool Active=>Health>0;
    internal bool Manual {get;private set;}
    internal bool RejoinFailed {get;private set;}
    internal int Recoveries {get;private set;}
    internal int Denials {get;private set;}
    internal ReturnPath Recovery {get;private set;}
    float retryTime;
    internal bool Disembark {get;private set;}
    internal float RequestAt {get;private set;}=float.PositiveInfinity;
    internal int Health {get;private set;}
    internal int Capacity=>Side>0?1180:1275;
    internal int Arrivals {get;private set;}
    internal int Reliefs {get;private set;}
    float checkAgain;
    internal int BlockedTicks {get;private set;}
    internal int Sightings {get;private set;}
    internal float TrafficWait {get;private set;}
    internal int Entries {get;private set;}
    internal int Exits {get;private set;}
    internal int Losses {get;private set;}
    internal float WaitUntil {get;private set;}
    internal float DistanceDriven {get;private set;}
    internal float ReleaseTime {get;private set;}
    internal bool Parked {get;private set;}
    internal bool CanRelease=>Path==null||(!RejoinFailed&&!Manual&&Path.Released(Tank));
    internal TankSide LastSide {get;private set;}
    internal bool HoldFire {get;set;}
    internal bool Overwatch=true;
    internal bool Depart=true;
    internal bool OnSite(int id)=>Active&&ArmourApproach.InPosition(Tank,id,Gate);
    readonly int[] circuit;
    int index;
    float stalled;

    internal Squadron(Platoon battle,int team)
    {
        Pool=battle;
        Side=team;
        bool ork=team<0;
        Tank=ork?new KillBursta():new Baneblade();
        Gate=new ShotWorld(this,this,FireCaps.Standard,this);
        Lane=Clear;
        circuit=ork?new[]{2,6,9,11,9,6,2,12}:new[]{9,6,2,12,2,6,9,11};
    }

    internal void Spawn(float grace)
    {
        var home=Side>0?Baneblade.Home:KillBursta.Home;
        if(!Spawn(grace,home))throw new InvalidOperationException("Occupied apron");
    }

    internal bool Spawn(float grace,Dock home)
    {
        if(Active||Manual)throw new InvalidOperationException("Live vehicle");
        Tank.Reset(home);
        Tank.Tick(1f/60,new Drive(Brake:true),Gate);
        if(Tank.Blocked)return false;
        Health=Capacity;
        index=0;
        Order(Side>0?SunreachRoads.West:SunreachRoads.East,circuit[index]);
        WaitUntil=Pool.Time+grace;
        Pool.SetPose?.Invoke(this);
        return true;
    }

    void Order(int from,int to)
    {
        Crew.Reset();
        CrossingWatch.Cancel();
        Path=new ArmourApproach(from,to,Side<0,Gate);
        Recovery=new ReturnPath(Tank,Path,Gate);
        Parked=RejoinFailed=false;
        RequestAt=float.PositiveInfinity;
        stalled=0;
    }

    internal void Request(float dt)
    {
        bool wants=Active&&!Manual&&!RejoinFailed&&Path.Waiting(Tank);
        if(wants&&Path.From==6)
        {
            // Decline the grant while the descent would meet the advancing
            // machine. Another crew can use the common ramp in the meantime.
            if(CrossingWatch.Brake(Pool.Battle.City,Tank,Path,dt,true))wants=false;
        }
        if(!wants)RequestAt=float.PositiveInfinity;
        else if(!float.IsFinite(RequestAt))RequestAt=Pool.Time;
    }

    internal int Wound(int points)
    {
        if(!Active||points<=0)return 0;
        int hit=Math.Min(Health,points);
        Health-=hit;
        if(!Active)
        {
            Losses++;
            ReleaseTime=Pool.Time+40;
            Manual=Disembark=false;
            Pool.SetPose?.Invoke(this);
        }
        return hit;
    }

    internal void Tick(float dt,Drive driver)
    {
        if(!Active)return;
        var start=Tank.State.Feet;
        bool priority=Pool.Pass.Owner==this;
        if(Manual)
        {
            CrossingWatch.Cancel();
            var intent=Disembark?new Drive(Brake:true,Weapon:Tank.Weapon):driver;
            Gate.Begin(true);
            try{Tank.Tick(dt,Gate.Screen(Tank,intent,dt),Gate);}
            finally{Gate.End();}
            Recovery.Observe();
        }
        else if(RejoinFailed&&Pool.Time>=WaitUntil&&Depart)
            FindRoute(dt,priority);
        else if(RejoinFailed||Pool.Time<WaitUntil&&!Parked||!Depart||
                !Parked&&!Path.Waiting(Tank)&&CrossingWatch.Brake(Pool.Battle.City,Tank,Path,dt))
            Tank.Tick(dt,new Drive(Brake:true,Weapon:Tank.Weapon),Gate);
        else
        {
            MarkedTarget? target=HoldFire||!Overwatch||Path.Holding?null:Pool.Acquire?.Invoke(this);
            if(target.HasValue)Sightings++;
            if(CrossingWatch.Pacing&&Path.Holding&&!Path.Waiting(Tank))
                CrossingWatch.Roll(Tank,dt,Crew,Gate,Path.Leg);
            else Crew.Tick(Tank,dt,Gate,Path.Leg,target,weapon:2,roadGear:true);
            if(Path.Parked(Tank)&&!Parked)
            {
                Parked=true;Arrivals++;
                // A complete second climb takes about forty seconds once the first
                // column has cleared the ramp. Allow overlap at the crest.
                WaitUntil=Pool.Time+(Destination==6?58:19);
            }
            if(Parked&&Pool.Time>=WaitUntil&&!priority&&TankAccess.Stopped(Tank))
            {
                int next=(index+1)%circuit.Length;
                // A defeated crew starts from its own pass. Without this
                // check the far-side raider may keep the home works for all
                // remaining tickets even after the defending crew respawns.
                var land=Pool.Battle.Match.Land;
                bool defend=index==0&&Pool.Time>=checkAgain&&land!=null&&
                    land.Field[Side>0?0:4].Flag==-Side;
                if(defend)next=circuit.Length-1;
                bool escape=circuit[next]==6&&Path.To is 9 or 2&&
                    CrossingWatch.Threatened(Pool.Battle.City.Route,Tank);
                if(escape)next=(index+circuit.Length-1)%circuit.Length;
                if(Pool.CanDepart(this,Path.To,circuit[next]))
                {
                    if(escape)CrossingWatch.Divert();
                    if(defend)
                    {
                        checkAgain=Pool.Time+160;
                        Reliefs++;
                    }
                    index=next;
                    Order(Path.To,circuit[index]);
                }
                else TrafficWait+=dt;
            }
            stalled=Tank.Blocked?stalled+dt:0;
            if((Crew.NeedsRoute||stalled>1.26f)&&!Parked&&stalled>.32f)Rejoin();
        }
        if(Tank.Blocked)BlockedTicks++;
        DistanceDriven+=Distance(start,Tank.State.Feet);
        Pool.SetPose?.Invoke(this);
    }

    void FindRoute(float step,bool priority)
    {
        if(!Recovery.Busy)
        {
            if(Pool.Time<retryTime)
            {
                Tank.Tick(step,new Drive(Brake:true,Weapon:Tank.Weapon),Gate);
                return;
            }
            Recovery.Find(priority);
        }
        var other=Pool.Other(this);
        ReturnState state=Recovery.Tick(step,priority,
            other.Active?other.Tank.State.Feet:null,other.Active?other.Tank.State.Velocity:default);
        if(state==ReturnState.Denied)
        {
            Denials++;
            retryTime=Pool.Time+2.55f;
        }
        if(state!=ReturnState.Joined)return;
        Recoveries++;
        Crew.Reset();
        RejoinFailed=false;
        Parked=Path.Parked(Tank);
        stalled=0;
    }

    void Rejoin()
    {
        RejoinFailed=!Path.Rejoin(Gate,Tank.State.Feet,Pool.Pass.Owner==this);
        if(RejoinFailed)
        {
            retryTime=Pool.Time;
            Recovery.Find(Pool.Pass.Owner==this);
        }
        Crew.Reset();
        stalled=0;
        Parked=Path.Parked(Tank);
    }

    internal bool Enter(int team,Vector3 feet,float height,float radius)
    {
        if(!Active||Manual||Side!=team||!TankAccess.TryBoard(Tank,Gate,Lane,feet,height,radius,out var step))return false;
        LastSide=step.Side;
        TakeSeat();
        return true;
    }

    // The passenger stayed aboard during RTS. Resume only if the same
    // vehicle is alive and the vacated driver controls are still free.
    internal bool ResumeSeat(int team)
    {
        if(!Active||Manual||Side!=team)return false;
        TakeSeat(true);
        return true;
    }

    void TakeSeat(bool resuming=false)
    {
        // An arrival has released the shared approach. Driving from this bay
        // belongs to the plateau, not the queue hundreds of metres downhill.
        // Keep the circuit index and the next departure's permit checks.
        if(Parked&&Path.To==6&&Path.From!=6&&Pool.Pass.Owner!=this)
        {
            Path=new ArmourApproach(6,6,Side<0,Gate);
            Crew.Reset();
            resuming=false;
        }
        if(!resuming||Recovery.Busy)Recovery=new ReturnPath(Tank,Path,Gate);
        Recovery.Observe();
        Manual=true;
        Disembark=false;
        Entries++;
    }

    internal void Release()
    {
        if(!Manual)return;
        Manual=Disembark=false;
        Exits++;
        WaitUntil=Pool.Time+2.5f;
        Rejoin();
    }

    internal void StopAtExit()
    {
        if(Manual)Disembark=true;
    }

    internal bool Door(float height,float radius,out TankStep step)
    {
        step=default;
        return Active&&Manual&&Disembark&&TankAccess.TryExit(Tank,Gate,Lane,height,radius,LastSide,out step);
    }

    bool Clear(Vector3 a,Vector3 b,float h,float r)
    {
        var area=Pool.Terrain;
        if(!area.Clearance(a,b,h,r)||area.Molten(a)||area.Molten(b))return false;
        for(int i=0;i<=6;i++)
        {
            var q=Lerp(a,b,i/6f);
            if(Abs(Height(q.X,q.Z)-q.Y)>.18f||area.Molten(q))return false;
        }
        return Pool.Passage!=null&&Pool.Passage(this,a,b,h,r);
    }

    public float Height(float x,float z)=>Pool.Terrain.Terrain(x,z);

    public bool Passable(float x,float z,float radius)
    {
        var ground=Pool.Terrain;
        float y=Height(x,z);
        if(!float.IsFinite(x+z+y+radius)||y<=-59||Abs(x)+radius>=1258.8f||Abs(z)+radius>=1258.8f)return false;
        if(Abs(x)>210||Abs(z)>210)return true;
        return !ground.Molten(new(x,y,z));
    }

    public float Sweep(Vector3 p,Vector3 d,float limit,float radius)
    {
        var sand=Pool.Terrain;
        float stop=sand.Walls.Trace(p,d,limit,radius);
        stop=sand.Earth.Trace(p,d,stop,radius);
        stop=Pool.Battle.West.World.Cast(p,d,stop,radius);
        return Pool.Blockers?.Invoke(this,p,d,stop,radius)??stop;
    }

    public bool Allow(in Discharge shot,float reach)=>Active&&!HoldFire&&Gate.Manual==Manual&&
        Pool.Permission!=null&&Pool.Permission(this,in shot,reach);

    public void Fire(Discharge shot)
    {
        if(Active&&Gate.Open&&Gate.Manual==Manual)Pool.Fired?.Invoke(this,shot);
    }
}
