// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Battle coordinates. The signs and the sim derive their positions from the very
// same blocker that is removed by Dw4Gates. Unity Z has the opposite sign.
using System;
namespace NorthVandea;

internal readonly record struct Lever(GateId Id,bool Yard) {
    internal const float Radius=10f, Reach=22f, Depth=62f;
    internal bool Exists=>Id is GateId.West or GateId.South;
    internal int Index=>2*(int)Id+(Yard?0:1);
    internal float Level=>Yard?Gallery.Up:0;
    internal static GroundMark Along(GateId id,float inside,float across){
        var a=Survey.Aperture(id).Blocker;
        float x=(a.Left+a.Right)*.5f,z=(a.North+a.South)*.5f;
        return id==GateId.West?new(x+inside,z+across):new(x+across,z-inside);
    }
    internal GroundMark At=>Yard?Along(Id,Gallery.Depth,Id==GateId.West?-Gallery.Across:Gallery.Across)
                               :Along(Id,-Depth,Id==GateId.West?-32:32);
    internal GroundMark Foot=>Yard?Along(Id,Gallery.BaseDepth,Id==GateId.West?-Gallery.BaseAcross:Gallery.BaseAcross)
                                 :Along(Id,-Depth+7.65f,Id==GateId.West?-32:32);
    internal bool Contains(GroundMark p,float metres)=>Exists&&p.Good&&At.Distance2(p)<=metres*metres;
    internal static GroundMark Shot(GateId id,GroundMark origin){
        // Aim on the near lip. The LOS test must end immediately in front of
        // our closed sight shape. Never aim beyond the door at a hidden occupant.
        var m=Along(id,0,0);
        float side=id==GateId.West?origin.X-m.X:m.Z-origin.Z;
        float cross=id==GateId.West?origin.Z-m.Z:origin.X-m.X;
        return Along(id,side>0?4.25f:-4.25f,Math.Clamp(cross,-37f,37f));
    }
}

// Identity is checked again at request, continuously while working and on
// release. A switched selection, a new occupant or a recycled ID is not a key.
internal readonly record struct OperatorKey(int Slot,int Squad,nint Life,bool Computer) {
    internal bool Good=>Slot is >=1 and <=4&&Squad>0&&Life!=0;
}
internal readonly record struct CrewCheck(OperatorKey Key,GroundMark Centre,GroundMark Foot,
         bool Alive,bool GroundSquad,bool Selected,bool Available,bool Line,float Surface) {
    internal bool Valid(in Lever place)=>place.Exists&&Key.Good&&Alive&&GroundSquad&&
        (!place.Yard||Gallery.Supported(Surface))&&
        (Key.Computer||Selected)&&Available&&Line&&place.Contains(Centre,Lever.Reach)&&place.Contains(Foot,Lever.Radius);
}
internal interface IShift {
    bool At(in OperatorKey key,in Lever place);
}
internal enum TaskResult { None,Started,Remote,NoOperator,Wait,Occupied,Interrupted,Opened,Closed,Broken,Relayed }
internal readonly record struct LeverTask(OperatorKey Key,Lever Switch,bool Open,int Begin,int Cost){
    internal bool Active=>Cost>0&&Key.Good;
    internal int Meter(int tick)=>Active?Math.Clamp((tick-Begin)*100/Cost,0,100):0;
}
internal readonly record struct StrikeTicket(int Entity,int Start);
internal readonly record struct StrikeAt(StrikeTicket Ticket,int Faction,bool Hostile,bool StructureAllowed,
    bool Shielded,GroundMark Point,double Direct,double Blast,float Radius,double Efficiency,bool OtherTarget){
    internal bool Sound=>Ticket.Entity>0&&Ticket.Start>=0&&Faction is >=2 and <=4&&Hostile&&StructureAllowed&&
        !Shielded&&Point.Good&&double.IsFinite(Direct+Blast+Efficiency)&&Direct>=0&&Blast>=0&&
        Efficiency>0&&(Blast>0||Direct>0)&&float.IsFinite(Radius)&&Radius>=0;
    internal double Applied(GateId gate) {
        if(!Sound)return 0;
        var r=Survey.Aperture(gate).Blocker;
        double u=Point.X-Math.Clamp(Point.X,r.Left,r.Right);
        double v=Point.Z-Math.Clamp(Point.Z,r.North,r.South);
        double gap=Math.Sqrt(u*u+v*v);
        // The visible cladding extends half a metre past the survey collision slab.
        // Direct damage belongs to one object only. A real miss can still splash.
        bool face=gap<=.5;
        double centre=!OtherTarget&&face?Direct:0;
        double fraction=face?1:Radius>0?Math.Max(0,1-(gap-.5)/Radius):0;
        double value=Efficiency*(centre+Blast*fraction);
        return double.IsFinite(value)?value:0;
    }
}

internal readonly record struct HealthBar(double Left,double Total,int LastHit,int BrokenAt,GroundMark Strike=default,float Shift=0){
    internal bool Breached=>Total>0&&Left<=0;
    internal int Percent=>Total>0&&Left>0?(int)Math.Clamp(Math.Ceiling(100d*Left/Total),1,100):0;
}

internal sealed class GateWatch {
    internal const int OverrideSeconds=12;
    internal const int HomeSeconds=1, EntrySeconds=3;
    readonly Gate[] leaves;
    readonly int hz;
    readonly int[] force=new int[2],waiting=new int[2],cool=new int[2];
    readonly HealthBar[] shell=new HealthBar[2];
    readonly LeverTask[] work=new LeverTask[2];
    readonly TaskResult[] outcome=new TaskResult[2];
    readonly IPassage controller;
    readonly System.Collections.Generic.HashSet<StrikeTicket> processed=new();
    int last,pruneAt;
    internal int TimeOut=>hz*4;
    internal bool Stalled=>waiting[0]>=TimeOut||waiting[1]>=TimeOut;
    internal static double Capacity(double spawn)=>spawn>0&&double.IsFinite(spawn*4)?spawn*4:0;
    internal GateWatch(IPassage verified,int rate,int created,double spawn){
        double limit=Capacity(spawn);
        if(rate<1||rate>300||created<0||limit<=0)throw new ArgumentOutOfRangeException();
        controller=verified??throw new ArgumentNullException();
        hz=rate;last=created;
        leaves=new[]{new Gate(GateId.West,controller),new Gate(GateId.South,controller)};
        shell[0]=shell[1]=new(limit,limit,-1,-1);
    }
    internal HealthBar Health(GateId id)=>shell[(int)id];
    internal int Access(GateId id)=>force[(int)id]*100/(OverrideSeconds*hz);
    internal Leaves Present()=>new(leaves[0].Snapshot(),leaves[1].Snapshot(),Access(GateId.West),Access(GateId.South));
    internal GatePose Door(GateId id)=>leaves[(int)id].Snapshot();
    internal LeverTask Working(GateId id)=>work[(int)id];
    internal bool Resetting(GateId id)=>last<cool[(int)id]-1;
    internal TaskResult Result(GateId id)=>outcome[(int)id];

    internal bool Hit(in StrikeAt strike,int tick,out GateId id,out double loss){
        id=default;loss=0;
        if(!strike.Sound||tick<last||tick<strike.Ticket.Start||tick-strike.Ticket.Start>8*hz)return false;
        // The nearest impact surface can receive one damage packet, including
        // a hit during travel. A projectile arriving at a buried leaf does nothing.
        double west=strike.Applied(GateId.West),south=strike.Applied(GateId.South);
        if(west<=0&&south<=0)return false;
        id=west>=south?GateId.West:GateId.South;
        int i=(int)id;
        if(processed.Count>=512&&tick>=pruneAt){
            pruneAt=tick+hz;
            int cutoff=tick-8*hz;
            processed.RemoveWhere(x=>x.Start<cutoff);
        }
        // Never evict a still-live ticket or count it more than once.
        if(processed.Count>=16384||!processed.Add(strike.Ticket))return false;
        var gate=leaves[i];
        var face=gate.Snapshot();
        var prior=shell[i];
        if(!face.Visible||face.OffsetY<=-49.99||face.Phase is not
            (GatePhase.Sealed or GatePhase.Lowering or GatePhase.Raising)||prior.Breached)return false;
        double next=Math.Max(0,prior.Left-Math.Max(west,south));
        if(next>=prior.Left)return false;
        var changed=prior with{Left=next,LastHit=tick,BrokenAt=next>0?-1:tick,Strike=strike.Point,Shift=(float)face.OffsetY};
        if(!gate.SetSkin(changed.Percent))return false;
        loss=prior.Left-next;
        shell[i]=changed;
        if(changed.Breached){
            waiting[i]=0;work[i]=default;outcome[i]=TaskResult.Broken;
        }
        return true;
    }
    TaskResult Permission(int tick,GateId id,in OperatorKey unit,bool open){
        if(!unit.Good||id is not (GateId.West or GateId.South))return TaskResult.NoOperator;
        int k=(int)id;
        if(shell[k].Breached)return TaskResult.Broken;
        if(Stalled||tick<cool[k]||leaves[k].Phase!=(open?GatePhase.Sealed:GatePhase.Open))return TaskResult.Wait;
        if(unit.Slot!=Survey.Defender){
            if(!open)return TaskResult.Remote;
            if(Access(id)<100)return TaskResult.Relayed;
        }
        return TaskResult.None;
    }
    internal TaskResult Start(int tick,GateId id,in OperatorKey unit,bool open,IShift crew){
        if(tick!=last||crew==null)return TaskResult.NoOperator;
        var allowed=Permission(tick,id,unit,open);
        if(allowed!=TaskResult.None)return allowed;
        int k=(int)id;
        if(work[k].Active)return TaskResult.Wait;
        var at=new Lever(id,unit.Slot==Survey.Defender);
        if(!crew.At(unit,at))return TaskResult.NoOperator;
        if(!open&&controller.IsOccupied(id))return TaskResult.Occupied;
        work[k]=new(unit,at,open,tick,hz*(at.Yard?HomeSeconds:EntrySeconds));
        return outcome[k]=TaskResult.Started;
    }
    TaskResult Apply(in LeverTask task){
        // The local contact was accepted for this exact state. The final veto
        // is the native occupancy and navigation reservation. No forced close.
        var id=task.Switch.Id;
        if(!task.Open&&controller.IsOccupied(id))return TaskResult.Occupied;
        if(!leaves[(int)id].Operate(Survey.Defender))return TaskResult.Wait;
        cool[(int)id]=last+hz;
        return task.Open?TaskResult.Opened:TaskResult.Closed;
    }
    internal void Step(int now,Posts posts,IShift crew){
        if(now<last)throw new InvalidOperationException("battle clock rewound");
        if(now==last)return;
        bool adjacent=now-last==1;
        int delta=Math.Min(now-last,Math.Max(1,hz/4));
        last=now;
        for(int i=0;i<2;i++){
            var door=leaves[i];
            var post=posts.At(2+i);
            bool foe=post.Occupied&&post.Slot!=Survey.Defender;
            force[i]=foe&&adjacent?Math.Min(OverrideSeconds*hz,force[i]+1):0;
            outcome[i]=TaskResult.None;
            var job=work[i];
            if(job.Active){
                if(!adjacent||Permission(now,door.Id,job.Key,job.Open)!=TaskResult.None||
                   crew==null||!crew.At(job.Key,job.Switch)){
                    outcome[i]=TaskResult.Interrupted;work[i]=default;
                }else if(now-job.Begin>=job.Cost){
                    outcome[i]=Apply(job);work[i]=default;
                }
            }
            var prior=door.Phase;
            if(prior is GatePhase.Breached or GatePhase.Open or GatePhase.Sealed){waiting[i]=0;continue;}
            door.Advance((double)delta/hz);
            if(door.Phase!=prior){waiting[i]=0;continue;}
            waiting[i]=Math.Min(TimeOut,waiting[i]+delta);
        }
    }
}
