// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Threading;
using KingArt.BattleLib;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Entities;
using KingArt.BattleLib.Entities.Control;
using KingArt.BattleLib.Navigation;
using Vectrics;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Ids=Il2CppSystem.Collections.Generic.List<int>;
using Log=DoW4AIAMap.Plugin;

namespace NorthVandea;
internal sealed partial class RidgeBattle : IShift {
    const int SelectionLimit=128;
    readonly Ids buttons=new();
    double starting;
    int gateProofs,seenAction;
    int offerDue;
    Switches previous;
    Battle sampling;

    // Only the original headquarters closest to the documented defending spawn.
    // Do not track tech, battle damage, repairs or a rebuilt headquarters.
    bool ReadCapacity(Battle b) {
        if(starting>0)return true;
        var s=b._structureSystem;
        if(s==null)return false;
        buttons.Clear();s.GetStructuresEntityIds(buttons);
        double chosen=0;
        int hq=0;
        for(int j=0;j<buttons.Count;j++) {
            int id=buttons[j];
            if(id<=0||!s.IsStructure(id,out var key)||s.GetEntityId(key)!=id||
               s.GetBattleSlotId(key)!=(Slot)Survey.Defender||!s.IsHeadquarters(id))continue;
            var p=s.GetStructurePosition(key);
            var m=new GroundMark(p.X,p.Y);
            if(!m.Good||NorthernArmy.Home[0].Distance2(m)>96*96)continue;
            if(hq!=0&&hq!=id)return false;
            hq=id;
            chosen=s.GetMaxHealth(key);
            if(GateWatch.Capacity(chosen)==0||!s.IsConstructionFinished(key))return false;
        }
        if(hq==0||chosen<=0)return false;
        starting=chosen;
        Log.L.LogInfo($"North Vandea • gate armour from spawn {hq} max {starting:0.##} each {starting*4:0.##}");
        return true;
    }

    static bool SelectedBy(Battle b,int slot,int unit){
        var p=b._battleParticipantSystem;
        if(p==null||slot<1||slot>4||unit<=0||p.LocalBattleSlotId!=(Slot)slot||
           !p.HasHumanOperator((Slot)slot)||p.IsBattleSlotRemoved((Slot)slot))return false;
        var real=p.LocalOperator?.Selection?.SelectedEntityIds;
        if(real==null||real.Count>SelectionLimit)return false;
        for(int j=0;j<real.Count;j++)if(real[j]==unit)return true;
        return false;
    }
    bool Operator(Battle b,in OperatorKey key,out Unit body,bool gun=false){
        body=null;
        if(!key.Good||!Matches(b)||b._isMultiplayerGame||b.CurrentTick!=now||b._combatSystem==null||
           b._unitSystem==null||b._behaviourSystem==null||b._battleParticipantSystem==null||
           (key.Computer?!Bot(b,key.Slot):key.Slot!=local||!SelectedBy(b,key.Slot,key.Squad)))return false;
        int id=key.Squad;var slot=(Slot)key.Slot;
        if(key.Slot!=1&&!b._battleParticipantSystem.IsEnemy(slot,(Slot)1))return false;
        if(!Life(b,id,slot,out var u)||u.Pointer!=key.Life||!u.IsActive||u.SyncIsInReserve||
           u.IsMarkedForDelayedDeath||(int)u.FlyingType!=0||(!gun&&u.HasVehicleMember())||
           b._unitSystem.HasMemberInTransit(id)||b._manableStructureSystem?.IsInManableStructure(id)==true||
           !b._behaviourSystem.TryGetBehaviour(id,out var brain)||brain==null||brain.IsUncontrollable||
           brain.CurrentState is not (UnitStateType.Idle or UnitStateType.CombatRanged)||
           !b._behaviourSystem.CanGetNewOrder(id)||Committed(b,id))return false;
        if(b._behaviourSystem.TryGetActiveOrder(id,out var active)&&active is not
           (UnitOrderType.Stationary or UnitOrderType.DoNothing or UnitOrderType.Defensive or
            UnitOrderType.Aggressive or UnitOrderType.AttackMove or UnitOrderType.AttackRanged))return false;
        body=u;
        return true;
    }
    bool IShift.At(in OperatorKey key,in Lever desk){
        try{return VerifyMember(key,desk);}
        catch(Exception fault){Warn("gate contact",fault);return false;}
    }
    bool VerifyMember(in OperatorKey key,in Lever desk){
        var b=sampling;
        if(b==null||!desk.Exists||desk.Yard!=(key.Slot==Survey.Defender)||
           !Operator(b,key,out var u)||b._navigationSystem==null||
           !b._combatSystem.TryGetDamageModelId(key.Squad,out var damage))return false;
        var position=u.Position;GroundMark centre=new(position.X,position.Y);
        if(!desk.Contains(centre,Lever.Reach)||!Relief.OnFoot(u.Identifier))return false;
        var q=desk.At;
        var goal=new Vector2D{X=q.X,Y=q.Z};
        if(!b._navigationSystem.IsLegalPosition(goal,NavMeshType.Ground))return false;
        for(int j=0;j<Math.Min(u.MemberCount,128);j++){
            int member=u.GetMemberEntityId(j);
            var cs=b._combatSystem;
            if(member<=0||!cs.TryGetDamageModelMemberId(member,out var m)||cs.GetDamageModelIdForMemberId(m)!=damage||
               cs.IsMemberDead(m)||b._unitSystem.IsMemberDying(member)||
               !b._unitSystem.TryGetMemberPosition(key.Squad,j,out var actual))continue;
            GroundMark p=new(actual.X,actual.Y);
            if(!desk.Contains(p,Lever.Radius)||!b._navigationSystem.IsLegalPosition(actual,NavMeshType.Ground))continue;
            var end=b._navigationSystem.Raycast(actual,goal,0,false);
            bool direct=q.Distance2(new(end.X,end.Y))<.01f;
            float floor=desk.Yard?Gallery.Above(desk.Id,p.X,p.Z):desk.Level;
            var proof=new CrewCheck(key,centre,p,true,true,!key.Computer,true,direct,floor);
            if(proof.Valid(desk))return true;
        }
        return false;
    }
    internal bool Signal(LocalOrder request){
        var v=View;
        if(retired||request==null||v==null||v.Status!=Shutters.Ready||
           !request.Recent(v.Generation,v.Tick,v.Hz,v.Local))return false;
        var at=v.Handles.At(request.Gate);
        if(request.Contact!=(request.Contact.Battery?at.Weapon:at.Crew))return false;
        return Interlocked.CompareExchange(ref input,request,null)==null;
    }

    SignalBox Panel(Battle b,GateId id,bool fresh) {
        try{return Offers(b,id,fresh);}
        catch(Exception fault){
            Warn("gate offer",fault);
            return new(default,default,watch.Health(id),0,0,false,false,0);
        }
    }
    SignalBox Offers(Battle b,GateId id,bool fresh) {
        GatePose pose=watch.Door(id);
        var post=new Lever(id,local==1);
        var job=watch.Working(id);
        var state=watch.Health(id);
        int meter=job.Active&&job.Key.Slot==local?job.Meter(now):0;
        bool open=pose.Phase==GatePhase.Open;
        bool usable=pose.Phase is GatePhase.Sealed or GatePhase.Open;
        bool active=usable&&!job.Active&&!state.Breached;
        bool resetting=active&&watch.Resetting(id);
        var last=previous.At(id);
        var ids=b._battleParticipantSystem.LocalOperator?.Selection?.SelectedEntityIds;
        int count=ids==null||ids.Count>SelectionLimit?0:ids.Count;
        Hand handle=default,aim=default;
        bool near=false;
        if(active&&count>0&&local is >=1 and <=4){
            if(!fresh&&pose.Phase==shown.At(id).Phase&&last.Capacity==count&&last.Resetting==resetting&&!last.Busy&&
               (!last.Crew.Valid||SelectedBy(b,local,last.Crew.Operator.Squad))&&
               (!last.Weapon.Valid||SelectedBy(b,local,last.Weapon.Operator.Squad))){
                handle=last.Crew;aim=last.Weapon;near=last.Contact;
            }else{
                // Stable tie break under multi-select. The action is attached to one
                // real unit only. No order is manufactured for the rest of the group.
                bool attack=local>1&&!open;
                for(int j=0;j<count;j++){
                    int entity=ids[j];
                    if(!Life(b,entity,(Slot)local,out var unit))continue;
                    var who=new OperatorKey(local,entity,unit.Pointer,false);
                    var c=unit.Position;
                    GroundMark where=new(c.X,c.Y);
                    if(!where.Good)continue;
                    if(post.Contains(where,Lever.Reach)&&(!handle.Valid||entity<handle.Operator.Squad)&&((IShift)this).At(who,post)){
                        near=true;
                        if(!resetting&&(local==1||attack&&watch.Access(id)==100))
                            handle=new(who,local==1?(open?LatchChoice.Close:LatchChoice.Open):LatchChoice.Override);
                    }
                    if(attack&&(!aim.Valid||aim.Choice!=LatchChoice.Cease&&entity<aim.Operator.Squad)){
                        if(Gunning(id,who))aim=new(who,LatchChoice.Cease);
                        else if(GunOffer(b,who,id))aim=new(who,LatchChoice.Bombard);
                    }
                }
            }
        }
        return new(handle,aim,state,meter,job.Active&&job.Key.Slot==local?job.Key.Squad:0,
                   job.Active&&(local==1||job.Key.Slot==local),near,count,resetting);
    }
    static string GateName(GateId id)=>id==GateId.West?"West":"South";
    void Status(GateId id,TaskResult result,bool localPrompt){
        string side=GateName(id);
        if(result==TaskResult.Opened||result==TaskResult.Closed){
            if(gateProofs++<48)Log.L.LogInfo($"North Vandea • {id} {result} operator confirmed at {now}");
            offerDue=now;
        }
        if(!localPrompt)return;
        Notify(result switch {
            TaskResult.Started=>side+"  •  Keep squad at control",
            TaskResult.Occupied=>side+"  •  Clear the passage",
            TaskResult.Broken=>side+"  •  Gate destroyed",
            TaskResult.Interrupted=>side+"  •  Operation interrupted",
            TaskResult.Opened=>side+"  •  Lowering",
            TaskResult.Closed=>side+"  •  Securing",
            TaskResult.Relayed=>side+"  •  Secure the outpost first",
            TaskResult.NoOperator=>side+"  •  Select squad at control",
            _=>side+"  •  Gate busy"
        });
    }
    void Attend(Battle b){
        sampling=b;
        try{
            var beforeWest=watch.Working(GateId.West);var beforeSouth=watch.Working(GateId.South);
            watch.Step(now,sites,this);
            for(int j=0;j<2;j++){
                GateId id=(GateId)j;
                var prior=j==0?beforeWest:beforeSouth;
                var outcome=watch.Result(id);
                if(outcome!=TaskResult.None)
                    Status(id,outcome,!prior.Key.Computer&&prior.Active&&prior.Key.Slot==local);
            }
            var ask=Interlocked.Exchange(ref input,null);
            if(ask!=null&&ask.Recent(serial,now,hz,local)){
                var who=ask.Contact.Operator;
                bool open=ask.Contact.Choice is LatchChoice.Open or LatchChoice.Override;
                if(ask.Contact.Battery){
                    try{if(!HandleGun(b,ask.Gate,ask.Contact))Notify("No eligible gun on target");}
                    catch(Exception fault){Warn("gate weapon",fault);Notify("Gate targeting unavailable");}
                }else if(local==1?ask.Contact.Choice is LatchChoice.Open or LatchChoice.Close:
                                   ask.Contact.Choice==LatchChoice.Override)
                    Status(ask.Gate,watch.Start(now,ask.Gate,who,open,this),true);
                offerDue=now;
            }
            AttendGuns(b);
            try{AttendDetail(b);}catch(Exception fault){Warn("gate detail",fault);}
            bool refresh=now>=offerDue;
            previous=new(Panel(b,GateId.West,refresh),Panel(b,GateId.South,refresh));
            if(refresh)offerDue=now+Math.Max(1,hz/8);
        }finally{sampling=null;}
    }
}
