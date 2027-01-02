// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Battle=KingArt.BattleLib.Battle;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Unit=KingArt.BattleLib.Entities.Unit;
using VisionMark=KingArt.BattleLib.Public.Combat.BattleSlotsVision.VisibilityStatus;
using Which=KingArt.BattleLib.Combat.UnitAttachmentTargeting;
using Resource=KingArt.BattleLib.Resources.ResourceType;
using Reason=KingArt.BattleLib.Messages.Public.ResourceChangeReason;
using Heal=KingArt.BattleLib.Control.Actions.HealUnitAction;
using ListIds=Il2CppSystem.Collections.Generic.List<int>;

namespace Demeisen.Chaos;

// Active in a local single-player battle only. All effect writes occur in the
// same managed update as the host spell executor. Admissions are read-only.
internal static class Invocations {
    readonly record struct Body(int Owner,int Id,int Dm,nint Pointer,string UnitId,int Leader,Vector3 Position,bool Vehicle){
        internal bool Good=>Id>0&&Pointer!=0&&Leader>0;
        internal bool SameLife(Body other)=>Good&&other.Owner==Owner&&other.Id==Id&&other.Dm==Dm&&
            other.Pointer==Pointer&&other.UnitId==UnitId;
    }
    readonly record struct Hold(Body Who,nint Behaviour,bool Accepted,int Target);
    sealed class Active {
        internal InvocationRule Rule;
        internal int Start,Previous=-1,LastVisit=-32,Count,Seen,Ordered,Logged;
        internal readonly List<Body> Party=new(40);
        internal float Lost,Stolen;
        internal Body Actor,Target;
        internal bool Released;
        internal readonly List<Hold> Locks=new();
        internal readonly HashSet<int> Applied=new();
    }
    delegate bool Hit(Battle battle,int id,float amount,out float before,out float after);
    static Hit hit;
    static FieldInfo code,listedR,listedP;
    static MethodInfo mark,visual;
    static Dictionary<string,InvocationRule> rules;
    static readonly List<Active> live=new(12);
    [ThreadStatic] static ListIds ids;
    static nint game;
    static int previous=-1,news;
    static long seed;
    static void Log(string msg){
        if(news++<320)Plugin.Logbook.LogInfo("Chaos | invoke "+msg);
    }
    static void Patch(Harmony h,Type type,string name,string call,bool prefix=false){
        var method=AccessTools.Method(type,name);
        if(method==null||!method.IsStatic)throw new MissingMethodException(type.FullName,name);
        var hook=new HarmonyMethod(typeof(Invocations),call);
        if(prefix)h.Patch(method,prefix:hook);
        else h.Patch(method,postfix:hook);
    }
    internal static void Attach(Harmony h){
        var owner=AccessTools.TypeByName("DoW4UAPort.Spells");
        if(owner==null||!SharedWard.Compatible(owner.Assembly.GetName().Name,owner.Module.ModuleVersionId))
            throw new MissingMemberException("ability host");
        rules=null;
        Patch(h,owner,"CanStart",nameof(Allowed));
        Patch(h,owner,"AiWants",nameof(Allowed));
        var barrage=AccessTools.TypeByName("DoW4UAPort.Barrage");
        var ability=AccessTools.TypeByName("DoW4UAPort.AbilityFx");
        var spell=owner.GetNestedType("Spell",BindingFlags.Public|BindingFlags.NonPublic);
        code=AccessTools.Field(spell,"Unit");
        listedR=AccessTools.Field(spell,"R");
        listedP=AccessTools.Field(spell,"P");
        if(code?.FieldType!=typeof(string)||listedR?.FieldType!=typeof(float)||listedP?.FieldType!=typeof(float))
            throw new MissingMemberException("ability price schema");
        Patch(h,barrage,"RunStages",nameof(FinishCard),true);
        mark=AccessTools.Method(barrage,"MarkCast");
        visual=AccessTools.Method(ability,"Land");
        hit=AccessTools.Method(barrage,"Damage").CreateDelegate<Hit>();
        if(mark==null||code?.FieldType!=typeof(string)||visual==null)throw new MissingMemberException("ability hooks");
        Patch(h,barrage,"Tick",nameof(Advance));
        rules=InvocationRule.Read(Path.Combine(Plugin.Pack,"aia-research-costs.json"));
        Plugin.Logbook.LogInfo("Chaos | five caster ability routes ready");
        try{ChangeWatch.Install();}catch(Exception e){Plugin.Warn("bolt registration",e);}
    }
    static bool Local(Battle b)=>b!=null&&b.Pointer!=IntPtr.Zero&&!b._isMultiplayerGame&&b.CurrentTick>0&&
        b._battleParticipantSystem!=null&&b._unitSystem!=null&&b._combatSystem!=null&&b._behaviourSystem!=null;
    static Body Copy(Battle b,int id){
        if(id<=0||!b._unitSystem.TryGetUnit(id,out Unit u)||u==null||u.EntityId!=id||u.MemberCount<1)return default;
        var cs=b._combatSystem;
        if(!cs.TryGetDamageModelId(id,out var dm)||cs.IsDead(dm,Which.Both))return default;
        var pos=Vectrics.Vector2DUtil.ToVector3(u.Position,0f);
        if(!float.IsFinite(pos.sqrMagnitude))return default;
        return new((int)u.BattleSlotId,id,(int)dm,u.Pointer,u.Identifier,u.GetMemberEntityId(0),pos,u.HasVehicleMember());
    }
    static bool Current(Battle b,Body who,bool leader=false){
        var found=Copy(b,who.Id);
        return who.SameLife(found)&&(!leader||found.Leader==who.Leader);
    }
    static bool Enemy(Battle b,int slot,int other){
        if(other==slot||other<=0||other>8)return false;
        var side=b._battleParticipantSystem;
        return side.IsBattleSlotIdValid((Slot)other)&&side.IsEnemy((Slot)slot,(Slot)other);
    }
    static void Collect(Battle b,int slot,List<Body> found){
        ids??=new ListIds();ids.Clear();
        b._unitSystem.GetBattleSlotUnitsEntityIds((Slot)slot,ids);
        for(int i=0;i<ids.Count;i++){
            var u=Copy(b,ids[i]);
            if(u.Good&&u.Owner==slot&&!u.UnitId.StartsWith("unit_cha_ritual_",StringComparison.Ordinal)&&
                InvocationRule.Resolve(u.UnitId)==null)found.Add(u);
        }
    }
    static bool Free(Battle b,Body u)=>u.Good&&b._behaviourSystem.TryGetBehaviour(u.Id,out var model)&&
        model!=null&&!model.IsUncontrollable;
    static bool Eligible(Battle b,Body u,InvocationKind kind){
        var cs=b._combatSystem;
        if(!u.Good||!cs.TryGetDamageModelId(u.Id,out var dm)||(int)dm!=u.Dm||cs.IsInvulnerable(dm)||
           !b._unitSystem.TryGetUnit(u.Id,out Unit row)||row==null||row.Pointer!=u.Pointer)return false;
        if(Battle.Instance==null||Battle.Instance.Pointer!=b.Pointer)return false;
        var structures=Battle.ConstructorSystem;
        if(structures==null)return false;
        return TargetClasses.Allows(u.UnitId,(int)cs.GetTag(dm),u.Vehicle,structures.IsConstructor(u.Id),
            (int)row.FlyingType!=0,kind);
    }
    static bool ValidTarget(Battle b,Body u,int slot){
        var cs=b._combatSystem;
        return Enemy(b,slot,u.Owner)&&Eligible(b,u,InvocationKind.Gaze)&&Free(b,u)&&cs.TryGetDamageModelId(u.Id,out var dm)&&
               !cs.IsInvulnerable(dm)&&cs.HasBattleSlotVision((Slot)slot,dm);
    }
    static bool Find(Battle b,Slot slot,InvocationRule rule,out Body actor,out Body target){
        actor=default;target=default;
        if(!Local(b)||(int)slot<1||(int)slot>8||!b._battleParticipantSystem.IsBattleSlotIdValid(slot)||
           (int)b._battleParticipantSystem.GetFaction(slot)!=6||b._researchSystem==null||
           !b._researchSystem.IsResearched(slot,rule.Tech))return false;
        if(rule.Kind==InvocationKind.Sight&&b._combatSystem.BattleSlotsVision==null)return false;
        var allies=new List<Body>();
        Collect(b,(int)slot,allies);
        var hostile=new List<Body>();
        if(rule.Kind==InvocationKind.Gaze){
            for(int j=1;j<=8;j++)if(Enemy(b,(int)slot,j))Collect(b,j,hostile);
        }
        float best=900f;
        foreach(var ally in allies){
            if(!rule.Allows(ally.UnitId)||!Free(b,ally))continue;
            if(rule.Kind!=InvocationKind.Gaze){
                if(!actor.Good||ally.Id<actor.Id)actor=ally;
                continue;
            }
            foreach(var u in hostile){
                float d=(ally.Position-u.Position).sqrMagnitude;
                if(d>best||d==best&&target.Good&&(ally.Id>actor.Id||ally.Id==actor.Id&&u.Id>=target.Id))continue;
                if(!ValidTarget(b,u,(int)slot))continue;
                best=d;actor=ally;target=u;
            }
        }
        return actor.Good;
    }
    static void Allowed(Battle __0,Slot __1,string __2,ref bool __result){
        if(!__result)return;
        string key=InvocationRule.Resolve(__2);
        if(key==null)return;
        __result=false;
        try{
            if(rules!=null&&rules.TryGetValue(key,out var r))
                __result=Find(__0,__1,r,out _,out _);
        }catch(Exception e){Plugin.Warn("ability admission",e);}
    }
    static bool Take(Battle b,Active use,Body who,int target=0){
        var bs=b._behaviourSystem;
        if(!Current(b,who,true)||!bs.TryGetBehaviour(who.Id,out var model)||model==null||
           model.Pointer==IntPtr.Zero||model.IsUncontrollable)return false;
        bs.OrderHalt(who.Id);
        if(!Current(b,who,true)||model.IsUncontrollable)return false;
        // A native change can succeed before returning an error. Record the
        // recipient first and check identity again before the next operation.
        int i=use.Locks.Count;
        use.Locks.Add(new(who,model.Pointer,target>0,target));
        bool issued=target>0&&bs.OrderAttack(who.Id,target,default).DidAcceptOrder;
        use.Locks[i]=new(who,model.Pointer,issued,target);
        if(!Current(b,who,true)||!bs.TryGetBehaviour(who.Id,out var latest)||latest==null||
           model.Pointer!=latest.Pointer||latest.IsUncontrollable){
            use.Locks.RemoveAt(i);return false;
        }
        bs.SetUncontrollable(who.Id,true);
        if(!Current(b,who,true)||!bs.TryGetBehaviour(who.Id,out var actual)||actual==null||
           model.Pointer!=actual.Pointer||!actual.IsUncontrollable){
            var item=use.Locks[i];use.Locks.RemoveAt(i);
            if(!Unlock(b,item))releasing.Add(item);
            return false;
        }
        if(issued)use.Ordered++;
        return true;
    }
    static readonly List<Hold> releasing=new(8);
    static bool Unlock(Battle b,Hold item){
        var bs=b._behaviourSystem;
        int id=item.Who.Id;
        if(!Current(b,item.Who)||!bs.TryGetBehaviour(id,out var model)||model==null||
           model.Pointer!=item.Behaviour)return true;
        if(model.IsUncontrollable){
            try{bs.SetUncontrollable(id,false);}
            catch(Exception e){Plugin.Warn("release control",e);}
            if(!bs.TryGetBehaviour(id,out var now)||now==null||now.Pointer!=item.Behaviour||
               !Current(b,item.Who))return true;
            if(now.IsUncontrollable)return false;
        }
        if(item.Accepted&&item.Target>0&&bs.GetTargetEntityId(id)==item.Target)bs.OrderHalt(id);
        return true;
    }
    static void Release(Battle b,Active use){
        for(int j=use.Locks.Count-1;j>=0;j--){
            var item=use.Locks[j];
            try{
                if(!Unlock(b,item)){
                    releasing.Add(item);
                    Log($"pending release t{b.CurrentTick} actor={item.Who.Id}");
                }
            }catch(Exception e){Plugin.Warn("individual ability release",e);}
        }
        use.Locks.Clear();
    }
    static void Effect(Active use,Body location,float extent){
        try{
            var b=Battle.Instance;
            if(!Local(b))return;
            var local=b._battleParticipantSystem.LocalBattleSlotId;
            if(!b._battleParticipantSystem.IsBattleSlotIdValid(local))return;
            if(use.Actor.Owner!=(int)local&&location.Owner!=(int)local){
                var cs=b._combatSystem;
                if(!cs.TryGetDamageModelId(location.Id,out var dm)||(int)dm!=location.Dm||
                   !cs.HasBattleSlotVision(local,dm))return;
            }
            visual.Invoke(null,new object[]{use.Rule.Id,location.Position,extent});
        }
        catch(Exception e){Plugin.Warn("ability visual",e);}
    }
    // Each completion comes through the port's Done.Add(card.id) gate once.
    // Re-read a setter that throws. It may already have committed the change.
    static bool SetBalance(Battle b,Slot slot,Resource currency,float before,float wanted){
        var rs=b._resourceSystem;
        if(!float.IsFinite(before)||!float.IsFinite(wanted))return false;
        if(before==wanted)return true;
        for(int pass=0;pass<2;pass++){
            if(rs.GetResource(slot,currency)!=before)return false;
            try{rs.SetResource(slot,currency,Reason.Scripting,wanted);}
            catch(Exception e){Plugin.Warn("ability balance write",e);}
            float after=rs.GetResource(slot,currency);
            if(after==wanted)return true;
            if(after!=before)return false;
        }
        return false;
    }
    static void Credit(Battle b,Slot slot,string key,float amountR,float amountP){
        if(amountR==0&&amountP==0)return;
        var rs=b._resourceSystem;
        float r=rs.GetResource(slot,Resource.Requisition),p=rs.GetResource(slot,Resource.Power);
        bool wroteR=false,done=false;
        try{
            if(!SetBalance(b,slot,Resource.Requisition,r,r+amountR))return;
            wroteR=true;
            if(!SetBalance(b,slot,Resource.Power,p,p+amountP))return;
            done=true;
        }finally{
            if(!done&&wroteR){
                if(!SetBalance(b,slot,Resource.Requisition,r+amountR,r))
                    Plugin.Warn("ability balance changed during refund",new InvalidOperationException(key));
            }
            var dr=rs.GetResource(slot,Resource.Requisition)-r;
            var dp=rs.GetResource(slot,Resource.Power)-p;
            Log($"refund t{b.CurrentTick} slot={(int)slot} {key} R={dr} P={dp} settled={done}");
            if(!done)Plugin.Warn("ability refund refused",new InvalidOperationException(key));
        }
    }
    static void Reset(Battle b){
        if(!Local(b)){
            live.Clear();releasing.Clear();game=0;previous=-1;return;
        }
        if(game==b.Pointer&&seed==b.RandomSeed&&b.CurrentTick>=previous)return;
        live.Clear();releasing.Clear();game=b.Pointer;seed=b.RandomSeed;previous=-1;news=0;
    }
    // The base host already owns queue debit, recheck of the finished
    // recharge, and retiring the production token after this returns.
    static bool FinishCard(Battle __0,Slot __2,int __3,object __4){
        if(__4==null||code==null)return true;
        string key=InvocationRule.Resolve(code.GetValue(__4)as string);
        if(key==null)return true;
        var b=__0;
        if(b==null||b.Pointer==IntPtr.Zero||b._isMultiplayerGame||b.CurrentTick<=0||
            (int)__2!=__3||__3<1||__3>8||b._battleParticipantSystem==null||
            !b._battleParticipantSystem.IsBattleSlotIdValid(__2)||(int)b._battleParticipantSystem.GetFaction(__2)!=6)
            return false;
        float costR=(float)listedR.GetValue(__4),costP=(float)listedP.GetValue(__4);
        if(!float.IsFinite(costR)||!float.IsFinite(costP)||costR<0||costP<0){
            Plugin.Warn("ability price invalid",new InvalidDataException(key));return false;
        }
        Active use=null;
        bool started=false;
        try{
            if(rules==null||!rules.TryGetValue(key,out var rule)||costR!=rule.Req||costP!=rule.Power||!Local(b))return false;
            Reset(b);
            use=new Active{Rule=rule,Start=b.CurrentTick};
            if(!Find(b,__2,rule,out use.Actor,out use.Target)||!Take(b,use,use.Actor))return false;
            if(use.Target.Good&&!Take(b,use,use.Target))return false;
            if(!Current(b,use.Actor,true)||use.Target.Good&&!Current(b,use.Target,true))return false;
            mark.Invoke(null,new object[]{__3,__4});
            live.Add(use);started=true;
            Log($"begin t{b.CurrentTick} slot={__3} {key} actor={use.Actor.Id} target={use.Target.Id} start={use.Start} end={use.Start+rule.End}");
            Effect(use,use.Actor,5);
        }catch(Exception e){Plugin.Warn("ability resolution",e);}
        finally{
            if(!started){
                if(use!=null)Release(b,use);
                try{Credit(b,__2,key,costR,costP);}
                catch(Exception e){Plugin.Warn("ability refund fault",e);}
            }
        }
        return false;
    }
    static int Mate(Body foe,List<Body> party){
        int target=0;float d=float.PositiveInfinity;
        foreach(var peer in party){
            if(peer.Owner!=foe.Owner||peer.Id==foe.Id||!peer.Good)continue;
            float distance=(foe.Position-peer.Position).sqrMagnitude;
            if(distance<d||distance==d&&peer.Id<target){target=peer.Id;d=distance;}
        }
        return target;
    }
    static bool Sight(Battle b,Active use,Body subject,int age){
        var combat=b._combatSystem;
        var sensor=combat.BattleSlotsVision;
        Slot owner=(Slot)use.Actor.Owner;
        if(sensor==null||!combat.TryGetDamageModelId(subject.Id,out var dm)||(int)dm!=subject.Dm)return false;
        bool baseline=combat.HasBattleSlotVision(owner,dm);
        if(baseline)return true;
        // Publish only on behalf of this caster and battle slot. Ordinary fog
        // owns the next update. Never clear another source of current vision.
        int others=0,after=0;
        bool trace=use.Logged<12;
        if(trace)for(int j=1;j<=8;j++)
            if(j!=use.Actor.Owner&&j!=subject.Owner&&b._battleParticipantSystem.IsBattleSlotIdValid((Slot)j)&&
                combat.HasBattleSlotVision((Slot)j,dm))others|=1<<j;
        sensor.SetObjectVisionStatus(owner,dm,subject.Id,VisionMark.Visible,use.Actor.Id,false);
        bool seen=combat.HasBattleSlotVision(owner,dm);
        if(trace){
            for(int j=1;j<=8;j++)
                if(j!=use.Actor.Owner&&j!=subject.Owner&&b._battleParticipantSystem.IsBattleSlotIdValid((Slot)j)&&
                  combat.HasBattleSlotVision((Slot)j,dm))after|=1<<j;
            Log($"sight t{b.CurrentTick} source={use.Actor.Id} owner={use.Actor.Owner} foe={subject.Id} seen={seen} other={others}->{after} age={age}");
            use.Logged++;
        }
        return seen;
    }
    static void Area(Battle b,Active use,int age,bool sight){
        int count=0;
        if(!use.Released&&!sight){
            Release(b,use);use.Released=true;
            Effect(use,use.Actor,9);
        }
        var party=use.Party;
        for(int j=1;j<=8;j++){
            if(!Enemy(b,use.Actor.Owner,j))continue;
            party.Clear();Collect(b,j,party);
            // Build the recipient and peer set before any order or lock. A
            // higher armour class cannot become a target through a neighbour.
            if(!sight)for(int k=party.Count-1;k>=0;k--){
                var who=party[k];
                if(!Eligible(b,who,InvocationKind.Confusion)||
                   (!use.Applied.Contains(who.Id)&&!Free(b,who))||
                   (who.Position-use.Actor.Position).sqrMagnitude>4000000)party.RemoveAt(k);
            }
            foreach(var u in party){
                if((u.Position-use.Actor.Position).sqrMagnitude>4000000)continue;
                if(sight){
                    if(Sight(b,use,u,age))use.Seen++;
                    use.Applied.Add(u.Id);count++;
                }else if(!use.Applied.Contains(u.Id)){
                    int friend=Mate(u,party);
                    if(!Take(b,use,u,friend))continue;
                    use.Applied.Add(u.Id);count++;
                    if(use.Applied.Count<=8){
                        var hold=use.Locks[^1];
                        Log($"control t{b.CurrentTick} victim={u.Id} friend={friend} issued={hold.Accepted} observed={b._behaviourSystem.GetTargetEntityId(u.Id)}");
                    }
                }
            }
        }
        if(use.Count==0||age%80==0)
            Log($"area t{b.CurrentTick} actor={use.Actor.Id} age={age} reached={count} total={use.Applied.Count} orders={use.Ordered} visibleReads={use.Seen}");
        use.Count++;
    }
    static bool Strike(Battle b,Active use,int age){
        var target=use.Target;
        var cs=b._combatSystem;
        if(!Current(b,target,true)||!Eligible(b,target,InvocationKind.Gaze)||!Enemy(b,use.Actor.Owner,target.Owner)||
           !cs.TryGetDamageModelId(target.Id,out var dm)||cs.IsInvulnerable(dm))return false;
        var pulse=GazeStep.Between(use.Previous,age);
        if(pulse==default)return true;
        if(!b._unitSystem.TryGetUnit(target.Id,out Unit u)||u==null||u.MemberCount<=0)return false;
        float health=cs.GetCurrentHealth(dm,Which.Both);
        float floor=0;
        if(u.MemberCount>1&&(!cs.TryGetNextMemberHealthRange(dm,out floor,out var upper)||
             floor<=0||upper<health-.01f||upper<=floor))return false;
        float amount=pulse.Damage(health,floor);
        if(amount>0&&hit(b,target.Id,amount/u.MemberCount,out float before,out float after)){
            float lost=Math.Clamp(before-after,0,amount);
            use.Lost+=lost;
            float requested=pulse.Restore(lost);
            if(requested>0&&Current(b,use.Actor,true)&&cs.TryGetDamageModelId(use.Actor.Id,out var self)){
                float missing=cs.GetMaxHealth(self,Which.Both)-cs.GetCurrentHealth(self,Which.Both);
                var gained=missing>0&&float.IsFinite(missing)?Heal.HealUnit(use.Actor.Id,Math.Min(requested,missing)):0;
                if(float.IsFinite(gained)&&gained>0)use.Stolen+=gained;
            }
            if(use.Count==0||pulse.Finish||age%16==0)
                Log($"gaze t{b.CurrentTick} target={target.Id} leader={target.Leader} hp={before:F3}->{after:F3} floor={floor:F3} loss={lost:F3} final={pulse.Finish}");
        }
        if(use.Count==0||pulse.Finish||use.Previous<82&&age>=82)Effect(use,target,pulse.Finish?6:2);
        use.Count+=pulse.First+pulse.Second+(pulse.Finish?1:0);
        return !pulse.Finish;
    }
    static bool Step(Battle b,Active use,int age){
        if(age<0||!Current(b,use.Actor,true))return false;
        var kind=use.Rule.Kind;
        if(kind==InvocationKind.Gaze)return Strike(b,use,age);
        if(age>=use.Rule.End)return false;
        bool sight=kind==InvocationKind.Sight;
        if(age-use.LastVisit>=(sight?1:16)&&(sight||age>=use.Rule.Channel)){
            Area(b,use,age,sight);use.LastVisit=age;
        }
        return true;
    }
    static void Advance(){
        try{ChangeWatch.Paint(Battle.Instance,visual);}catch(Exception e){Plugin.Warn("bolt display",e);}
        if(live.Count==0&&releasing.Count==0)return;
        try{
            var b=Battle.Instance;
            if(b==null){live.Clear();releasing.Clear();return;}
            if(b.CurrentTick<=0){live.Clear();releasing.Clear();previous=-1;return;}
            if(!Local(b))return;
            Reset(b);
            if(b.CurrentTick==previous)return;
            previous=b.CurrentTick;
            for(int j=releasing.Count-1;j>=0;j--){
                var left=releasing[j];
                try{
                    if(!Unlock(b,left))continue;
                    releasing.RemoveAt(j);
                    Log($"release retired t{previous} actor={left.Who.Id}");
                }catch(Exception e){Plugin.Warn("retry release",e);}
            }
            for(int i=live.Count-1;i>=0;i--){
                var use=live[i];bool keep=false;
                int age=previous-use.Start;
                try{keep=Step(b,use,age);use.Previous=age;}
                catch(Exception e){Plugin.Warn("ability update",e);}
                if(keep)continue;
                Release(b,use);
                live.RemoveAt(i);
                Log($"end t{previous} {use.Rule.Id} age={age} actor={use.Actor.Id} pulses={use.Count} affected={use.Applied.Count} damage={use.Lost:F3} restored={use.Stolen:F3} active={live.Count}");
            }
        }catch(Exception e){Plugin.Warn("ability clock",e);}
    }
}
