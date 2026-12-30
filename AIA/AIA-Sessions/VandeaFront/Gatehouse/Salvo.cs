// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Fire support is a request for one of the unit's real point-capable weapons.
// No TriggerWeapon, injected projectile, damage to an entity, ammunition or
// cooldown edit. Requests confer no damage. The physics callback below is
// independent and can also receive shells aimed by another native ability.
using System;
using KingArt.BattleLib;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Entities.Control;
using HarmonyLib;
using Vectrics;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Tag=KingArt.BattleLib.Combat.DamageModel.DamageModelTag;
using Mounts=Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Combat.WeaponModelId>;
using Log=DoW4AIAMap.Plugin;
namespace NorthVandea;

internal static partial class FieldService {
    internal static bool Firing {get;private set;}
    static void Strikes(){
        try{
            var method=AccessTools.DeclaredMethod(typeof(CombatSystem),nameof(CombatSystem.ProcessAreaOfEffectDamage),
                new[]{typeof(CombatAreaOfEffect)})??throw new MissingMethodException("gate shell readback");
            hooks.Patch(method,postfix:new HarmonyMethod(typeof(FieldService),nameof(Pressure)) {priority=Priority.Last});
            Firing=true;
            Log.L.LogInfo("North Vandea • gate impact listener ready");
        }catch(Exception ex){
            Firing=false;
            Log.L.LogWarning("North Vandea • gate fire unavailable "+ex.Message);
        }
    }
    static void Pressure(CombatSystem __instance,CombatAreaOfEffect __0){
        var r=Current;
        if(r==null)return;
        try{
            var b=Battle.Instance;
            if(r.Matches(b)&&__instance!=null&&b._combatSystem?.Pointer==__instance.Pointer&&__0!=null)
                r.Contact(b,__0);
        }catch(Exception err){r.Warn("shell",err);}
    }
}

internal sealed partial class RidgeBattle {
    readonly record struct PointGun(OperatorKey Team,WeaponModelId Id,nint Instance,GroundMark Position,int Due){
        internal bool Active=>Team.Good&&Id!=WeaponModelId.Invalid&&Instance!=0;
    }
    readonly PointGun[,] orders=new PointGun[2,5];
    readonly Mounts arsenal=new();
    int fireReports,hitsReceived;

    internal void Contact(Battle b,CombatAreaOfEffect fx) {
        if(watch==null||shutters!=Shutters.Ready||road==null||road.Suspended||b._isMultiplayerGame||
           b.CurrentTick<now||fx.Id==CombatAreaOfEffectId.Invalid)return;
        int who=(int)fx.BattleSlotId;
        if(who<2||who>4)return;
        var centre=fx.Position;
        float reach=fx.Radius;
        if(!float.IsFinite(reach)||reach<0||
           !(Survey.Aperture(GateId.West).Blocker.Touches(centre.X,centre.Y,reach+.5f)||
             Survey.Aperture(GateId.South).Blocker.Touches(centre.X,centre.Y,reach+.5f)))return;
        var slots=b._battleParticipantSystem;
        if(slots==null||!slots.DoesBattleSlotHaveValidOperator((Slot)who)||slots.IsBattleSlotRemoved((Slot)who)||
           !slots.IsEnemy((Slot)who,(Slot)Survey.Defender)||!CombatSystem.CanTargetBattleSlot(fx,(Slot)Survey.Defender)||
           fx.DirectShieldHit||fx.OwnerEntityId<=0||string.IsNullOrEmpty(fx.SourceWeaponIdentifier)||
           !b._combatSystem.TryGetAreaOfEffectEntityId(fx.Id,out int effect)||effect!=fx.EntityId||
           !Dw4Casemates.Match(b))return;
        var data=fx.SimulationData;
        if(data!=null&&data.Shape==CombatAreaOfEffect.ShapeType.Cone)return;
        // Use the weapon's own structure efficiency. A zero coefficient is a veto.
        var scale=data?.DamageEfficiency;
        int tag=(int)Tag.Structure;
        float armour=scale!=null&&scale.Count>0?(scale.Count>tag?scale[tag]:0):1f;
        var hit=new StrikeAt(new(effect,fx.StartTick),who,true,true,false,new(centre.X,centre.Y),
                            fx.DirectHitDamage,fx.SplashDamage,reach,armour,fx.DirectHitEntityId>0);
        int tick=b.CurrentTick;
        if(!watch.Hit(hit,tick,out var id,out double cost))return;
        HealthBar bar=watch.Health(id);
        offerDue=tick;
        if(hitsReceived++<32||bar.Breached)
            Log.L.LogInfo($"North Vandea • {id} took {cost:0.##} from seat {who} at {tick} • {bar.Left:0.##}/{bar.Total:0.##}");
        if(bar.Breached){
            if(local==1||local==who)Notify(GateName(id)+" gate destroyed");
            Log.L.LogInfo($"North Vandea • {id} destroyed by enemy fire at {tick}");
        }
    }

    bool Gunning(GateId id,OperatorKey who)=>who.Good&&orders[(int)id,who.Slot].Team==who;
    static bool CanAim(CombatSystem cs,WeaponModelId id)=>cs._projectileExtensionSystem?.HasExtension(id)==true||
        cs._areaEffectExtensionSystem?.HasExtension(id)==true;

    // A clear point in range on the near face. Weapons with an explicit
    // target, another victim, or no native position attack are skipped.
    bool FindGun(Battle b,in OperatorKey who,GateId id,out PointGun chosen){
        chosen=default;
        if(!FieldService.Firing||watch==null||watch.Door(id).Phase!=GatePhase.Sealed||
           who.Slot<2||who.Slot>4||orders[(int)id,who.Slot].Active||
           orders[1-(int)id,who.Slot].Team==who||!Operator(b,who,out var current,true)||
           !b._behaviourSystem.TryGetBehaviour(who.Squad,out var control)||
           control.CurrentState!=UnitStateType.Idle)return false;
        var cs=b._combatSystem;
        if(cs.TryGetExplicitAttackTargetPosition(who.Squad,WeaponIterationMode.IncludeMembers,out _)||
           cs.TryGetExplicitAttackTargetId(who.Squad,WeaponIterationMode.IncludeMembers,out _))return false;
        var feet=current.Position;
        var spot=Lever.Shot(id,new(feet.X,feet.Y));
        if(!spot.Good)return false;
        var point=new Vector2D{X=spot.X,Y=spot.Z};
        arsenal.Clear();
        cs.FillEnabledWeaponIdsInto(who.Squad,WeaponIterationMode.IncludeMembers,arsenal,true);
        for(int i=0;i<arsenal.Count&&i<96;i++){
            var w=arsenal[i];
            if(w==WeaponModelId.Invalid||!cs.IsWeaponEnabled(w)||
               (cs.GetWeaponType(w)&CombatInteractionType.Ranged)==0||!CanAim(cs,w))continue;
            var gun=cs.GetWeapon(w);
            if(gun==null||gun.Pointer==IntPtr.Zero||gun.ModelId!=w||!gun.Enabled||gun.HasTargets()||
               gun.ExplicitTargetId!=DamageModelId.Invalid||gun.ExplicitTargetPosition?.IsSome==true||
               gun.SourceUnitEntityId!=who.Squad&&gun.ManagingEntityId!=who.Squad&&gun.OwningEntityId!=who.Squad)continue;
            var from=cs.GetWeaponPosition(w);
            float d=spot.Distance2(new(from.X,from.Y));
            if(!float.IsFinite(d)||!float.IsFinite(gun.MinRange+gun.MaxRange)||gun.MaxRange<=0||
               d<gun.MinRange*gun.MinRange||d>gun.MaxRange*gun.MaxRange||
               !cs.HasPossibleAttackTarget(w,point))continue;
            chosen=new(who,w,gun.Pointer,spot,now+hz*18);
            if(gun.IsMainWeapon)break;
        }
        return chosen.Active;
    }
    bool GunOffer(Battle b,OperatorKey who,GateId id){
        try{return FindGun(b,who,id,out _);}
        catch(Exception fault){Warn("gate weapon offer",fault);return false;}
    }
    static bool StillAiming(CombatSystem cs,PointGun request){
        if(!request.Active||cs==null||!cs.TryGetWeaponIdentifier(request.Id,out _))return false;
        var gun=cs.GetWeapon(request.Id);
        if(gun==null||gun.Pointer!=request.Instance||gun.ModelId!=request.Id||
            gun.SourceUnitEntityId!=request.Team.Squad&&gun.ManagingEntityId!=request.Team.Squad&&gun.OwningEntityId!=request.Team.Squad||
            gun.ExplicitTargetId!=DamageModelId.Invalid)return false;
        var target=gun.ExplicitTargetPosition;
        if(target==null||!target.IsSome)return false;
        var q=target.value;
        return request.Position.Distance2(new(q.X,q.Y))<.0001f;
    }
    bool ClearGun(Battle b,GateId id,int who){
        var req=orders[(int)id,who];
        orders[(int)id,who]=default;
        if(!req.Active)return false;
        if(!Matches(b)||!b._unitSystem.TryGetUnit(req.Team.Squad,out KingArt.BattleLib.Entities.Unit living)||living==null||
           living.Pointer!=req.Team.Life||living.BattleSlotId!=(Slot)who||!StillAiming(b._combatSystem,req))return false;
        b._combatSystem.ResetExplicitAttackTarget(req.Id);
        return true;
    }
    bool StartGun(Battle b,OperatorKey squad,GateId id) {
        if(!FindGun(b,squad,id,out var req))return false;
        var cs=b._combatSystem;
        var at=new Vector2D{X=req.Position.X,Y=req.Position.Z};
        if(!cs.SetExplicitAttackTarget(req.Id,at))return false;
        orders[(int)id,squad.Slot]=req;
        if(fireReports++<20)
            Log.L.LogInfo($"North Vandea • {id} fire order seat {squad.Slot} at {now} • impact pending");
        return true;
    }
    bool HandleGun(Battle b,GateId id,Hand aim){
        if(!aim.Valid||!aim.Battery||aim.Operator.Computer||aim.Operator.Slot!=local||local==1||
           !SelectedBy(b,local,aim.Operator.Squad))return false;
        if(aim.Choice==LatchChoice.Cease){
            if(!Gunning(id,aim.Operator)||!ClearGun(b,id,local))return false;
            Notify("Gate bombardment stopped");
        }else{
            if(!StartGun(b,aim.Operator,id))return false;
            Notify("Gate targeted  •  Awaiting fire");
        }
        return true;
    }
    void AttendGuns(Battle b,bool clear=false){
        for(int k=0;k<2;k++)for(int s=2;s<=4;s++){
            var req=orders[k,s];
            if(!req.Active)continue;
            try{
                var door=(GateId)k;
                if(clear||now>=req.Due||watch==null||watch.Door(door).Phase!=GatePhase.Sealed||
                   !Operator(b,req.Team,out _,true)||!StillAiming(b._combatSystem,req))
                    ClearGun(b,door,s);
            }catch(Exception ex){orders[k,s]=default;Warn("fire order",ex);}
        }
    }
}
