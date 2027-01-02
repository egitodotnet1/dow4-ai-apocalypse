// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Innate slot 2 for the two Lords of Change. No building, research, or extra order.
using System;
using System.Collections.Generic;
using UnityEngine;
using Battle=KingArt.BattleLib.Battle;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Unit=KingArt.BattleLib.Entities.Unit;
using Order=KingArt.BattleLib.Entities.Control.UnitOrderType;
using Which=KingArt.BattleLib.Combat.UnitAttachmentTargeting;
using DM=KingArt.BattleLib.Combat.DamageModelId;
using DamageCause=KingArt.BattleLib.Public.Combat.DamageCause;
using Flags=KingArt.BattleLib.DamageFlags;
using UnitIds=Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Combat.UnitId>;
using Ids=Il2CppSystem.Collections.Generic.List<int>;

namespace Demeisen.Chaos;

internal sealed class ChangeBolt {
    internal delegate void Present(Slot viewer,int when,string cue,Vector3 at,float radius);
    internal const string Host="unit_cha_lord_of_change", Daemon="unit_dae_lord_of_change";
    internal const string Lightning="unit_cha_bolt_of_change_greater";
    const int TrackLimit=32, MemberLimit=256, Review=4;
    int rate;
    const float Reach=45, Splash=8;
    internal readonly record struct Timing(int Delay,int Reuse) {
        internal static Timing Of(string id,int rate)=>id switch {
            Host=>new(2*rate,16*rate),
            Daemon=>new((13*rate+9)/10,40*rate),
            _=>default
        };
    }
    readonly record struct Life(Slot Side,int Id,DM Model,nint Pointer,int Leader,string Type) {
        internal bool Same(Life other)=>other.Id>0&&Side==other.Side&&Id==other.Id&&
            Model==other.Model&&Pointer==other.Pointer&&Type==other.Type;
    }
    readonly record struct Drop(Life Victim,int Member);
    sealed class Cast {
        internal Life Owner,Target;
        internal int Seen,At,Ready;
        internal void Cancel(){At=0;Target=default;}
    }
    readonly List<Cast> tracks=new(8);
    readonly List<Drop> touched=new(32);
    readonly HashSet<int> members=new(64);
    UnitIds roster;
    Ids nearby;
    nint scene;
    long seed;
    int tick,review,report;
    bool busy;
    static bool Local(Battle b)=>b!=null&&b.Pointer!=IntPtr.Zero&&!b._isMultiplayerGame&&b.CurrentTick>0&&
        b._unitSystem!=null&&b._combatSystem!=null&&b._behaviourSystem!=null&&b._battleParticipantSystem!=null;
    static bool Side(Battle b,Slot slot)=>(int)slot is >=1 and <=8&&b._battleParticipantSystem.IsBattleSlotIdValid(slot);
    static bool Faction(Battle b,Slot slot)=>Side(b,slot)&&(int)b._battleParticipantSystem.GetFaction(slot)==6;
    static bool Opposed(Battle b,Slot owner,Slot other)=>owner!=other&&Side(b,other)&&b._battleParticipantSystem.IsEnemy(owner,other);
    static bool In(Vector3 a,Vector3 b,float radius) {
        float x=a.x-b.x,z=a.z-b.z;
        return x*x+z*z<=radius*radius;
    }
    static Vector3 Point(Unit u)=>Vectrics.Vector2DUtil.ToVector3(u.Position,0f);
    static bool Living(Battle b,int id,out Life life,out Unit unit) {
        life=default;unit=null;
        var cs=b._combatSystem;
        if(id<=0||!b._unitSystem.TryGetUnit(id,out unit)||unit==null||unit.EntityId!=id||unit.Pointer==IntPtr.Zero||
           !unit.IsActive||unit.IsMarkedForDelayedDeath||unit.SyncIsInReserve||unit.MemberCount<=0||
           !cs.TryGetDamageModelId(id,out var dm)||cs.IsDead(dm,Which.Both))return false;
        life=new(unit.BattleSlotId,id,dm,unit.Pointer,unit.GetMemberEntityId(0),unit.Identifier);
        return life.Leader>0&&!string.IsNullOrEmpty(life.Type);
    }
    static bool Here(Battle b,Life life,int member)=>member>0&&
        b._combatSystem.TryGetDamageModelMemberId(member,out var id)&&
        b._combatSystem.GetDamageModelIdForMemberId(id)==life.Model&&!b._combatSystem.IsMemberDead(id);
    void Discover(Battle b,Slot slot,string type) {
        roster??=new UnitIds();roster.Clear();
        b._unitSystem.GetUnitIds(type,slot,roster);
        for(int i=0;i<roster.Count;i++){
            int id=b._unitSystem.GetUnitEntityId(roster[i]);
            if(!Living(b,id,out var owner,out _)||owner.Side!=slot||owner.Type!=type)continue;
            Cast prior=null;
            foreach(var item in tracks)if(item.Owner==owner){prior=item;break;}
            if(prior==null){
                if(tracks.Count>=TrackLimit)continue;
                prior=new(){Owner=owner};
                tracks.Add(prior);
            }
            prior.Seen=tick;
        }
    }
    void Gather(Battle b) {
        if(tick<review)return;
        review=tick+Review;
        for(int n=1;n<=8;n++){
            var slot=(Slot)n;
            if(!Faction(b,slot))continue;
            Discover(b,slot,Host);Discover(b,slot,Daemon);
        }
        for(int j=tracks.Count-1;j>=0;j--){
            var track=tracks[j];
            if(track.Seen==tick)continue;
            track.Cancel();
            if(track.Ready<=tick||!Living(b,track.Owner.Id,out var who,out _)||track.Owner!=who)
                tracks.RemoveAt(j);
        }
    }
    static bool Visible(Battle b,Life actor,Life other,Unit unit) {
        var cs=b._combatSystem;
        return Opposed(b,actor.Side,other.Side)&&(int)unit.FlyingType==0&&
            !b._unitSystem.HasMemberInTransit(other.Id)&&(int)cs.GetTag(other.Model) is >=1 and <=8&&
            !cs.IsInvulnerable(other.Model)&&cs.HasBattleSlotVision(actor.Side,other.Model)&&
            cs.HasLineOfSight(actor.Id,other.Id,Reach);
    }
    static bool Aim(Battle b,Life owner,out Life foe,out Vector3 centre) {
        centre=default;foe=default;
        var plan=b._behaviourSystem;
        if(!Faction(b,owner.Side)||!Living(b,owner.Id,out var now,out var u)||now!=owner||
           !Here(b,owner,owner.Leader)||b._unitSystem.HasMemberInTransit(owner.Id)||
           !plan.TryGetBehaviour(owner.Id,out var brain)||brain==null||brain.IsUncontrollable||
           !plan.TryGetActiveOrder(owner.Id,out var order)||
           order is not (Order.AttackMelee or Order.AttackRanged or Order.AttackMove))return false;
        // An attack-move point alone is not permission. Use only the troop selected by the game.
        int raw=plan.GetTargetEntityId(owner.Id);
        if(raw<=0&&!plan.IsTryingToAttackInMelee(owner.Id,out raw)&&
           !plan.IsTryingToAttackInRange(owner.Id,out raw))return false;
        if(raw<=0)return false;
        if(!Living(b,raw,out foe,out var target)){
            if(!b._unitSystem.TryGetUnit(raw,out int parent)||!Living(b,parent,out foe,out target)||
               !Here(b,foe,raw))return false;
        }
        centre=Point(target);
        var origin=Point(u);
        return In(origin,centre,Reach)&&!In(origin,centre,Splash)&&Here(b,foe,foe.Leader)&&Visible(b,owner,foe,target);
    }
    // The original circle can strike allies. This is an automatic cast, so refuse
    // the entire release if a friendly model would be in the blast.
    bool Victims(Battle b,Life actor,Life foe,Vector3 centre) {
        touched.Clear();members.Clear();
        nearby??=new Ids();nearby.Clear();
        var us=b._unitSystem;us.GetAllUnitEntityIds(nearby);
        if(nearby.Count>4096)return false;
        bool primary=false;
        for(int j=0;j<nearby.Count;j++){
            if(!Living(b,nearby[j],out var u,out var row))continue;
            bool enemy=Opposed(b,actor.Side,u.Side);
            if(enemy&&(!In(centre,Point(row),Reach+Splash)||!Visible(b,actor,u,row)))continue;
            if(row.MemberCount>MemberLimit)return false;
            for(int k=0;k<row.MemberCount;k++){
                int id=row.GetMemberEntityId(k);
                if(!us.TryGetMemberPosition(u.Id,k,out var p)){
                    if(!enemy&&Here(b,u,id))return false;
                    continue;
                }
                var point=Vectrics.Vector2DUtil.ToVector3(p,0f);
                if(!float.IsFinite(point.x)||!float.IsFinite(point.z))return false;
                if(!In(point,centre,Splash)||!Here(b,u,id))continue;
                if(!enemy)return false;
                if(!members.Add(id))continue;
                if(touched.Count>=MemberLimit)return false;
                touched.Add(new(u,id));
                primary|=u==foe;
            }
        }
        return primary;
    }
    internal static int Amount(long world,int when,int caster,int member) {
        unchecked {
            uint x=(uint)(world^(world>>32))^(uint)caster*0x27d4eb2dU^(uint)member*0xa24baed5U^(uint)when;
            x^=x>>16;x*=0x7feb352dU;x^=x>>15;x*=0x846ca68bU;x^=x>>16;
            return 574+(int)(x%191);
        }
    }
    void Release(Battle b,Cast item,Life target,Vector3 centre,Present visual) {
        var who=item.Owner;
        if(!Victims(b,who,target,centre)||!Aim(b,who,out var last,out var at)||last!=target||!In(centre,at,.01f))return;
        var cs=b._combatSystem;
        var local=b._battleParticipantSystem.LocalBattleSlotId;
        bool show=Side(b,local)&&(local==target.Side||cs.HasBattleSlotVision(local,target.Model));
        // Consume before invoking any game code which could synchronously retire a unit.
        item.Ready=tick+Timing.Of(who.Type,rate).Reuse;
        int count=0;
        foreach(var pair in touched){
            if(!Living(b,who.Id,out var owner,out _)||owner!=who||!Faction(b,who.Side))break;
            if(!Living(b,pair.Victim.Id,out var u,out var unit)||!pair.Victim.Same(u)||
               !Visible(b,who,u,unit)||!Here(b,u,pair.Member)||
               !b._unitSystem.TryGetMemberIndex(u.Id,pair.Member,out int index)||
               !b._unitSystem.TryGetMemberPosition(u.Id,index,out var pos)||
               !In(Vectrics.Vector2DUtil.ToVector3(pos,0f),centre,Splash)||
               !cs.TryGetDamageModel(u.Model,out var hp)||hp==null||hp.EntityId!=u.Id||!(hp.CurrentHealth>0))continue;
            var cause=DamageCause.NonVisual(who.Id);
            if(cause==null||cause.AttackerEntityId!=who.Id)continue;
            var flag=Flags.InvulnerabilitySaveAsDamageReduction|
                (target.Same(u)?Flags.AoEDirectHit:Flags.AoESplashDamage);
            hp.ApplyNonHitDamageToMember(Amount(seed,tick,who.Id,pair.Member),0,0,flag,pair.Member,ref cause);
            count++;
        }
        if(show&&count>0){
            if(report++<48)Plugin.Logbook.LogInfo($"Chaos | Change t{tick} attempts={count} next={item.Ready}");
            visual(local,tick,Lightning,centre,Splash);
        }
    }
    void Step(Battle b,Cast item,Present visual) {
        if(tick<item.Ready||item.Seen+Review<=tick)return;
        if(!Aim(b,item.Owner,out var target,out var at)){item.Cancel();return;}
        if(item.Target!=target||item.At<=0){
            item.Target=target;
            item.At=tick+Timing.Of(item.Owner.Type,rate).Delay;
            return;
        }
        if(tick<item.At)return;
        item.Cancel();
        Release(b,item,target,at,visual);
    }
    void Clear() {
        tracks.Clear();members.Clear();touched.Clear();
        scene=0;tick=0;review=0;report=0;rate=0;
    }
    internal void Update(Battle b,Present visual) {
        if(busy)return;
        busy=true;
        try{
            if(!Local(b)||visual==null){Clear();return;}
            int now=b.CurrentTick;
            if(b.Pointer!=scene||b.RandomSeed!=seed||now<tick){
                Clear();
                rate=KingArt.BattleLib.SimulationConversionUtil.SecondsToTicks(1f);
                scene=b.Pointer;seed=b.RandomSeed;
            }
            if(rate is <8 or >128||now==tick)return;
            if(now-tick>Review)foreach(var item in tracks)item.Cancel();
            tick=now;Gather(b);
            foreach(var item in tracks)Step(b,item,visual);
        }catch(Exception e){
            foreach(var item in tracks)item.Cancel();
            if(report++<4)Plugin.Logbook.LogWarning("Chaos | Lords of Change "+e.GetBaseException().Message);
        }finally{busy=false;}
    }
}
