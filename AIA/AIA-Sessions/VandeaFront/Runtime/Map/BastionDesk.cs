// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Threading;
using KingArt.BattleLib;
using KingArt.BattleLib.Systems;
using Log=DoW4AIAMap.Plugin;

namespace NorthVandea;
internal enum WallAction { Show, Previous, Next, Build, Switch }
internal enum WallState { Empty, Requested, Setting, Building, Held, Active, External, Unbound, Fault }
internal sealed record WallKey(long Generation,int Issued,int Slot,int Revision,int Tower,WallAction Action);
internal sealed record WallView(int Revision,int Tower,bool Open,WallState State,int Progress,string Note,
                  int Confirm,int Good,int Ordered,int Held,int Active,int Other);

// A ticket starts only with a deliberate order sent via the player's local command
// stream. A pre-existing finished emplacement, even if paid, is never taken over.
internal sealed class BastionDesk {
    sealed class Reservation {
        internal WallState State;
        internal int Issued,Id,Progress,FirstComplete;
        internal bool Paid,SeenWorks,Enrolled,On;
        internal nint Pointer;
    }
    readonly int hz;
    readonly Reservation[] jobs=new Reservation[Survey.Count];
    readonly Magazine stock=new();
    readonly Dw4Casemates wall;
    int tower=3,revision=1,due,confirm,report,until,previous;
    bool open;
    string note;
    internal WallView Snapshot {get;private set;}
    internal BastionDesk(int rate,Dw4Casemates guns){hz=rate;wall=guns;}
    void Changed(){revision++;confirm=0;}
    void Message(string error,int time){
        note=error;
        until=time+3*hz;
    }
    void Display(int time,Battle b){
        int planned=0,held=0,active=0,other=0;
        for(int i=0;i<jobs.Length;i++){
            var r=jobs[i];
            if(r==null)continue;
            switch(r.State){
                case WallState.Requested:case WallState.Setting:case WallState.Building:planned|=1<<i;break;
                case WallState.Held:held|=1<<i;break;
                case WallState.Active:active|=1<<i;break;
                default:other|=1<<i;break;
            }
        }
        var picked=jobs[tower-1];
        string detail=null;
        if(open)detail=time<until?note:picked==null?stock.Quote(b,tower,out _):null;
        Snapshot=new(revision,tower,open,picked?.State??WallState.Empty,picked?.Progress??0,detail,confirm,
                     Magazine.Footing(),planned,held,active,other);
    }
    void Set(int seat,Reservation r,WallState result){
        if(r.State==result)return;
        r.State=result;
        if(tower==seat){Changed();until=0;}
    }
    void Pop(int seat,Reservation r,int now){
        if(r.Enrolled&&!wall.Removed(seat,r.Id)){
            Set(seat,r,WallState.Fault);
            return;
        }
        jobs[seat-1]=null;
        if(tower==seat){
            Changed();
            Message(r.Id==0?"Order not accepted":"Emplacement removed",now);
        }
    }
    void Power(int seat,Reservation r,bool enable){
        if(!r.Enrolled||r.State is not (WallState.Active or WallState.Held or WallState.External))return;
        var status=wall.Power(Survey.Defender,seat,r.Id,enable);
        switch(status){
            case OrderResult.Applied:
            case OrderResult.AlreadySet:
                r.On=enable;
                Set(seat,r,enable?WallState.Active:WallState.Held);
                break;
            case OrderResult.OtherSystemHolding:
                r.On=true;
                Set(seat,r,WallState.External);
                break;
            default:
                Set(seat,r,WallState.Fault);
                break;
        }
    }
    void Follow(int seat,Reservation r,int time,Battle b,bool refresh){
        if(r.Id==0){
            // Never recycle a late arrival into a new order or claim a
            // completion after the response window.
            if(time-r.Issued>hz*6){Pop(seat,r,time);return;}
            int found=stock.Anchor(seat);
            if(found<1)return;
            r.Id=found;
        }
        var seen=stock.Read(b,seat,r.Id);
        if(seen.Missing){Pop(seat,r,time);return;}
        if(r.State is WallState.Unbound or WallState.Fault)return;
        if(!seen.Ok||r.Pointer!=0&&r.Pointer!=seen.Address){Set(seat,r,WallState.Fault);return;}
        r.Pointer=seen.Address;
        if(r.Enrolled){
            if(seen.Phase!=StructurePhase.FinishedStructure){Set(seat,r,WallState.Fault);return;}
            // Existing powers are idempotent. This is a check of the bound
            // weapon keys and counters, never a second claim on a disable count.
            if(refresh)Power(seat,r,r.On);
            return;
        }
        if(seen.Phase is StructurePhase.ConstructionMarker or StructurePhase.ConstructionSite){
            if(r.FirstComplete!=0||r.State==WallState.Building&&seen.Phase==StructurePhase.ConstructionMarker){
                Set(seat,r,WallState.Fault);return;
            }
            r.Paid|=seen.Paid;
            r.SeenWorks=true;
            r.Progress=seen.Percent;
            Set(seat,r,seen.Phase==StructurePhase.ConstructionSite?WallState.Building:WallState.Setting);
            return;
        }
        if(seen.Phase!=StructurePhase.FinishedStructure||!r.SeenWorks){
            Set(seat,r,WallState.Unbound);return;
        }
        if(r.FirstComplete==0)r.FirstComplete=time;
        r.Paid|=seen.Paid;
        if(!r.Paid||(Magazine.Footing()&(1<<(seat-1)))==0){
            if(time-r.FirstComplete>=hz)Set(seat,r,WallState.Unbound);
            return;
        }
        var complete=new PaidSite(seat,r.Id,Survey.Defender,Survey.Requisition,Survey.Power,
                                 true,true,Survey.Structure,seen.X,seen.Z);
        var outcome=wall.PaidCompletion(complete);
        if(outcome==OrderResult.Applied){
            r.Enrolled=true;r.Progress=100;
            Set(seat,r,WallState.Held);
            Log.L.LogInfo($"North Vandea • M{seat:00} confirmed and on hold, entity {r.Id}, tick {time}");
        }else if(outcome==OrderResult.InvalidSite&&time-r.FirstComplete<2*hz){
            // The completed structure may receive its gun on a subsequent tick.
        }else{
            r.Enrolled=outcome==OrderResult.NeedsReview;
            Set(seat,r,r.Enrolled?WallState.Fault:WallState.Unbound);
        }
    }
    void Purchase(Battle b,int time){
        if(jobs[tower-1]!=null)return;
        bool accept=confirm>time;
        Changed();
        string fault=stock.Quote(b,tower,out var id);
        if(fault!=null){Message(fault,time);return;}
        fault=stock.Placement(b,tower,out var position);
        if(fault!=null){Message(fault,time);return;}
        until=0;
        if(!accept){confirm=time+4*hz;return;}
        // Final check is synchronous with command issuance. The engine owns
        // command dispatch, any additional requirements and the single payment.
        if(!Magazine.Local(b)||!Dw4Gates.Feasible(b)||!stock.Begin(b)||
           stock.Quote(b,tower,out var finalId)!=null||finalId!=id){
            Message("Conditions changed",time);return;
        }
        jobs[tower-1]=new(){Issued=time,State=WallState.Requested};
        stock.Request(b,id,position);
        Log.L.LogInfo($"North Vandea • M{tower:00} requested, tick {time}");
    }
    internal void Update(Battle b,int time,WallKey request){
        if(time<=previous)return;
        previous=time;
        bool quick=request!=null;
        if(confirm>0&&time>=confirm){Changed();quick=true;}
        if(!quick&&time<due&&time<report)return;
        due=time+Math.Max(1,hz/4);
        if(!open&&!quick&&Array.TrueForAll(jobs,c=>c==null)){
            report=time+hz;
            if(Snapshot==null)Display(time,b);
            return;
        }
        if(!Dw4Gates.Feasible(b)||!stock.Begin(b)){
            Changed();open=false;report=due;
            Snapshot=null;
            return;
        }
        bool refresh=report<=time;
        if(refresh)report=time+hz;
        for(int i=0;i<jobs.Length;i++){
            var item=jobs[i];
            if(item==null)continue;
            try{Follow(i+1,item,time,b,refresh||i==tower-1&&request?.Action==WallAction.Switch);}
            catch(Exception e){
                if(item.State!=WallState.Fault)Log.L.LogWarning("North Vandea • isolated gun seat "+(i+1)+" • "+e.Message);
                Set(i+1,item,WallState.Fault);
            }
        }
        if(request!=null&&request.Revision==revision&&request.Tower==tower&&request.Issued<=time&&
           request.Issued>=time-hz&&request.Slot==Survey.Defender){
            var current=jobs[tower-1];
            if(request.Action==WallAction.Show){open=!open;Changed();until=0;}
            else if(open)switch(request.Action){
                case WallAction.Next:case WallAction.Previous:
                    tower=(tower-1+(request.Action==WallAction.Next?1:jobs.Length-1))%jobs.Length+1;
                    Changed();until=0;break;
                case WallAction.Build:Purchase(b,time);break;
                case WallAction.Switch:
                    if(current!=null&&current.Enrolled)Power(tower,current,!current.On);
                    break;
            }
        }
        Display(time,b);
    }
    // If this adapter retires while the match is still valid, return only
    // our own remaining holds and only to the same native weapon instances.
    internal void Release(Battle b){
        Snapshot=null;
        if(!Dw4Casemates.Match(b)||!stock.Begin(b))return;
        for(int i=0;i<jobs.Length;i++){
            var r=jobs[i];
            if(r==null||!r.Enrolled||r.On)continue;
            try{
                var p=stock.Read(b,i+1,r.Id);
                if(p.Ok&&p.Address==r.Pointer&&p.Phase==StructurePhase.FinishedStructure)
                    wall.Power(Survey.Defender,i+1,r.Id,true);
            }catch(Exception e){Log.L.LogWarning("North Vandea • hold release "+e.Message);}
        }
    }
}

internal sealed partial class RidgeBattle {
    BastionDesk desk;
    WallKey keyStroke;
    bool batteryFault;
    int poll;
    internal bool SignalWall(WallKey key){
        if(retired||key==null||key.Generation!=serial||key.Slot!=Survey.Defender||View?.Magnus==null)return false;
        return Interlocked.CompareExchange(ref keyStroke,key,null)==null;
    }
    void RetireWall(Battle b){
        Interlocked.Exchange(ref keyStroke,null);
        var old=desk;desk=null;
        try{old?.Release(b);}catch(Exception fault){Warn("battery release",fault);}
    }
    WallView Battery(Battle b){
        if(batteryFault||desk==null&&now<poll)return null;
        try{
            poll=now+hz;
            var key=Interlocked.Exchange(ref keyStroke,null);
            if(!Magazine.Local(b)){
                if(desk!=null){RetireWall(b);batteryFault=true;}
                return null;
            }
            if(desk==null){
                if(!Dw4Gates.Feasible(b)||Dw4Casemates.ForCurrentBattle() is not { } guns)return null;
                desk=new(hz,guns);
            }
            if(key?.Generation!=serial)key=null;
            desk.Update(b,now,key);
            return desk.Snapshot;
        }catch(Exception e){
            Warn("Magnus controls",e);batteryFault=true;
            RetireWall(b);
            return null;
        }
    }
}
