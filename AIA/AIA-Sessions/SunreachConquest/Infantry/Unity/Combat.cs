using System;
using KingArt.BattleLib;
using KingArt.GameLib;
using Princeps.Field;
using UnityEngine;
using Vectrics;
using Troop=KingArt.BattleLib.Entities.Unit;
using V=System.Numerics.Vector3;
using Intent=Princeps.Field.Command;
using Structures=Assets.Code.Gameplay.Structures.StructureSystem;

namespace Princeps.Ground;

internal sealed partial class Control
{
    int lastVictim=-1;
    readonly Attribution attribution=new();
    static int[] Squad(Troop u)
    {
        if(u==null) return Array.Empty<int>();
        var members=new int[Math.Clamp(u.MemberCount,0,64)];
        for(int i=0;i<members.Length;i++) members[i]=u.GetMemberEntityId(i);
        return members;
    }
    float startHealth,startTotal,auditTo;
    int controlledAttack=-1;
    bool approaching;
    float orderedAt;
    Precision shotWindow;
    Vector3 firePosition;
    void StopAttack(bool leaving)
    {
        if(controlledAttack<0) return;
        if(!Valid()) { controlledAttack=-1;return; }
        float time=Time.time-orderedAt;
        var delta=WorldPos(unit.Position)-firePosition;
        delta.y=0;
        // A click orders a burst. Don't let that order turn into autonomous pursuit while aiming.
        bool lost=!Enemy(controlledAttack);
        var release=shotWindow.Read(Time.time,orderedAt,delta.magnitude,approaching,leaving,lost);
        if(release==FireEnd.Keep)return;
        if(shotWindow.Scoped && release==FireEnd.Shifted)
        {
            MarkRifle("REPOSITION",1.05f);
            if(Record.Inspect)Record.Event("sightStop",$"entity={Id} target={controlledAttack} age={time:0.000} delta={delta.magnitude:0.000}");
        }
        game.Halt();
        Record.Event("cease",$"actor={Id} target={controlledAttack} age={time:0.000} drift={delta.magnitude:0.000} lost={lost} leaving={leaving}");
        controlledAttack=-1;
    }
    internal float ConfirmedAt {get;private set;}=-100;
    internal float ConfirmedDamage {get;private set;}
    internal void Attribute(int attacker,int victim,float amount,int tick)
    {
        if(bound && !Passenger && (victim==Id || victim==member) && amount>0 &&
           attacker>=0 && attacker!=Id && Enemy(attacker) && battle._unitSystem.TryGetUnit(attacker,out Troop foe) &&
           foe!=null && foe.IsActive && !foe.IsMarkedForDelayedDeath)
        {
            // Use only this notification's visible origin. Do not track it into fog.
            incoming=(WorldPos(foe.Position)-Foot()).N();
            bearingUntil=Time.unscaledTime+.50f;
        }
        if(!bound || !attribution.Match(Id,attacker,victim,amount,Time.unscaledTime,out int target)) return;
        Record.Event("nativeHit",FormattableString.Invariant(
            $"tick={tick} attacker={attacker} unit={Id} target={target} receiver={victim} applied={amount:0.000}"));
        if(Enemy(target))
        {
            float hp=ReadHealth(target);
            if(lastVictim==target && hp>=0 && startHealth>hp)
            {
                Record.Event("health",FormattableString.Invariant(
                    $"tick={tick} unit={Id} target={target} baseline={startHealth:0.000} now={hp:0.000} concurrent=true"));
            }
        }
        ConfirmedDamage=amount;
        if(shotWindow.Scoped && target==rifleTarget)
            MarkRifle("HIT "+MathF.Round(amount).ToString("0"),.82f);
        ConfirmedAt=Time.unscaledTime;
    }
    float bearingUntil,nextPulse;
    V incoming;
    internal float Direction(Runner r)=>Time.unscaledTime<bearingUntil && !r.View.Shoulder?
        Condition.Bearing(incoming,r.Heading):float.NaN;
    static float ReadHealth(int id)=>ReadHealth(id,out _);
    static float ReadHealth(int id,out float maximum)
    {
        maximum=-1;
        var combat=Battle.CombatSystem;
        if(combat.TryGetDamageModelId(id,out var damage) && combat.TryGetDamageModel(damage,out var model) && model!=null)
        {
            maximum=model.MaxHealth;
            return model.CurrentHealth;
        }
        return -1;
    }
    static float Applied(int id)
    {
        if(Battle.CombatSystem.TryGetDamageMetrics(id,out var m) && m!=null)
            return m.Outgoing.AccumulatedAppliedDamage;
        return -1;
    }

    bool Enemy(int id)
    {
        var world=game.BattleView.EntitySystemActor;
        return id>=0 && world.TryGetActor(id,out var e) && e!=null && !e.InFogOfWar && e.Visible &&
               !e.IsNonTargetable && world.IsVisible(id) && battle._battleParticipantSystem.IsEnemy(slot,e.BattleSlotId);
    }
    void AuditHit()
    {
        if(lastVictim<0 || !bound) return;
        float time=Time.unscaledTime;
        if(time>auditTo || !Enemy(lastVictim))
        {
            Record.Event("result",$"actor={Id} target={lastVictim} closed or out of sight");
            lastVictim=-1;return;
        }
        float health=ReadHealth(lastVictim),total=Applied(Id);
        if(startHealth<0 || startTotal<0 || health<0 || total<0) return;
        float taken=startHealth-health,outgoing=total-startTotal;
        if(taken<=.001f || outgoing<=.001f) return;
        // Both deltas are real, but concurrent AI damage means they may come from different hits.
        Record.Event("damage",FormattableString.Invariant(
            $"actor={Id} target={lastVictim} before={startHealth:0.00} after={health:0.00} loss={taken:0.00} outgoingDelta={outgoing:0.00} concurrent=true"));
        lastVictim=-1;
    }

    internal static Transform Part(int id,int body,bool armored)
    {
        if(body<0) return null;
        if(armored)
        {
            var vehicles=Battle.VehicleSystem?.TryCast<Assets.Code.Gameplay.Vehicles.VehicleSystem>();
            return vehicles!=null && vehicles.TryGetVisualPuppet(body,out var visual) && visual!=null &&
                visual.UnitEntityId==id && visual.Model!=null?visual.Model.transform:null;
        }
        var infantry=Battle.PuppetSystem?.TryCast<Assets.Code.Gameplay.RunAndGunSystem>();
        return infantry!=null && infantry._entityIdToVisualPuppet.TryGetValue(body,out var soldier) &&
            soldier!=null && soldier.UnitEntityId==id && soldier._model!=null?soldier._model.transform:null;
    }
    internal bool Fire(Runner player,World world,bool melee,bool samePress=false,bool movingShot=false)
    {
        if(!bound || pending>=0 || riding || entering || !Valid()) return false;
        var from=LocalRifle && !melee?player.SightOrigin:player.Eye;
        var dir=player.Forward;
        bool nativeShoulder=!LocalRifle && !Vehicle && !melee && (!Gear.CloseCombat || PairedKit) && player.View.Shoulder;
        if(!LocalRifle)
        {
            from=player.View.Shoulder && !nativeShoulder?Foot().N()+V.UnitY*(Vehicle?3.25f:1.63f):player.View.Position;
            dir=V.Transform(V.UnitZ,player.View.Rotation);
        }
        var muzzle=nativeShoulder?player.Eye:player.Release?.From??from;
        bool closing=melee || Gear.CloseCombat && !PairedKit;
        bool personal=player.OriginKit;
        var range=personal && melee?1.88f:closing?3.25f:
            personal && player.Gun==Weapon.Pistol?MathF.Min(36f,unit.AttackRange):unit.AttackRange;
        if(!float.IsFinite(range) || range<=0) { Tell("No available attack");return false; }
        var pos=WorldPos(unit.Position);
        float max=closing?range:range+Math.Clamp(unit.UnitRadius,0,6)+5;
        bool offset=(LocalRifle || nativeShoulder) && !closing && V.DistanceSquared(from,player.Eye)>.0001f;
        float nearest=max+(offset?V.Distance(from,player.Eye):0);
        Target winner=default;
        int scanned=0,inRange=0,covered=0;
        string stop=null;
        float error=float.MaxValue;
        int candidate=-1;
        bool motor=false;
        void Score(int id,Vector3 point,float radius)
        {
            scanned++;
            var flat=point-pos;flat.y=0;
            if(flat.sqrMagnitude>MathF.Pow(range+Math.Clamp(unit.UnitRadius,0,6)+radius,2)) return;
            inRange++;
            if(Record.Inspect && V.Dot(point.N()-from,dir)>0)
                error=Math.Min(error,V.Cross(point.N()-from,dir).Length());
            var test=new Target(id,point.N(),radius,true,true,true);
            float best=nearest;
            if(!Intent.Intersect(from,dir,test,ref best)) return;
            // The crosshair can see past the right side of cover before the barrel can.
            // Check both legs against geometry. Keep all range rules based on the actual unit.
            if(offset && best>.075f && !world.ClearShot(from,dir,best-.065f,Part(Id,member,Vehicle),
                      Part(id,candidate,motor),out string sightStop))
            {
                covered++;stop="sight "+sightStop;return;
            }
            var line=from+dir*best-muzzle;
            if(offset && V.Dot(line,dir)<.05f) { covered++;stop="behind muzzle";return; }
            float distance=line.Length();
            if(distance>.075f && !world.ClearShot(muzzle,line/distance,distance-.065f,
                    Part(Id,member,Vehicle),Part(id,candidate,motor),out string reason))
            {
                covered++;stop=reason;return;
            }
            winner=test;nearest=best;
        }

        // Resolve positions only after passing the actual local view's visibility checks.
        var ids=game.BattleView.UnitSystemActor.GetAllUnitEntityIDs();
        for(int i=0;i<ids.Count;i++)
        {
            int id=ids[i];
            if(!Enemy(id) || !battle._unitSystem.TryGetUnit(id,out Troop u) ||
               u==null || !u.IsActive || u.IsMarkedForDelayedDeath) continue;
            bool armored=u.HasVehicleMember();
            if(personal && melee && armored) continue;
            int count=Math.Min(u.MemberCount,64);
            for(int j=0;j<count;j++)
            {
                if(!battle._unitSystem.TryGetMemberPosition(id,j,out var p)) continue;
                candidate=u.GetMemberEntityId(j);
                motor=armored;
                var foot=WorldPos(p);
                if(armored)
                {
                    float size=Math.Clamp(u.UnitRadius,.95f,3.7f);
                    Score(id,foot+Vector3.up*size*.77f,size);
                }
                else
                {
                    Score(id,foot+Vector3.up*.55f,.54f);
                    Score(id,foot+Vector3.up*1.30f,.54f);
                    Score(id,foot+Vector3.up*1.86f,.38f);
                }
            }
        }
        candidate=-1;
        var buildings=battle._structureSystem.TryCast<Structures>();
        if(buildings!=null && !(personal && melee))
        {
            structures.Clear();buildings.GetStructuresEntityIds(structures);
            for(int i=0;i<structures.Count;i++)
            {
                int id=structures[i];
                if(!Enemy(id) || !buildings.TryGetStructurePuppet(id,out var model) || model==null) continue;
                var bounds=model.GetBounds();
                if(!bounds.IntersectRay(new Ray(from.U(),dir.U()),out float hit) || hit>=nearest || hit<=.01f) continue;
                Score(id,from.U()+dir.U()*(hit+.06f),.09f);
            }
        }
        bool precision=!Vehicle && LocalRifle && !closing && player.Gun==Weapon.Sniper;
        bool moving=pilot.Moving;
        if(!winner.Enemy || !Enemy(winner.Entity) || !pilot.Attack(Validate(Id),winner,Time.unscaledTime,samePress,movingShot))
        {
            if(!winner.Enemy)
            {
                Tell(covered>0?"Line of fire blocked":"No exposed enemy in weapon range",.73f);
                if(Record.Inspect) Record.Event("miss",$"actor={Id} scanned={scanned} inRange={inRange} radius={unit.UnitRadius:0.00} nearRay={error:0.000} blocked={covered} reason={stop} from={from} dir={dir}");
            }
            return false;
        }
        AuditHit();
        if(lastVictim!=winner.Entity)
        {
            startHealth=ReadHealth(winner.Entity);
            startTotal=Applied(Id);
        }
        lastVictim=winner.Entity;auditTo=Time.unscaledTime+4.5f;
        try { if(!personal)Style(closing); }
        catch(Exception ex) { Record.Fault("optional melee stance",ex); }
        bool troop=battle._unitSystem.TryGetUnit(winner.Entity,out Troop victim);
        var attacking=Squad(unit);
        var defending=troop?Squad(victim):Array.Empty<int>();
        if(!Valid() || !Enemy(winner.Entity)) return false;
        if(EscortId==Id && (personal || precision))
        {
            if(precision)ReadRifle(winner.Entity,nearest,range);
            return LineRound(winner.Entity,nearest,range,player);
        }
        if(precision)
        {
            ReadRifle(winner.Entity,nearest,range);
            bool same=controlledAttack==winner.Entity && !approaching;
            bool working=same && (Battle.BehaviourSystem.IsStationaryAttackingInRanged(Id) ||
                         Battle.BehaviourSystem.GetTargetEntityId(Id)==winner.Entity);
            if(shotWindow.Maintain(same,working,Time.time))
            {
                // A repeated click preserves the live attack, its drift origin and its time limit.
                if(Record.Inspect)Record.Event("focusFire",$"unit={Id} target={winner.Entity} held={Time.time-orderedAt:0.000}");
                return true;
            }
        }
        game.Attack(winner.Entity,false);
        shotWindow=new(precision,moving,Time.time);
        if(offset && Record.Inspect)
            Record.Event("shoulderShot",FormattableString.Invariant(
              $"actor={Id} target={winner.Entity} start={from} muzzle={muzzle} contact={from+dir*nearest} shift={V.Distance(player.Eye,from):0.000} clear=True"));
        if(controlledAttack<0 || controlledAttack!=winner.Entity) firePosition=pos;
        approaching=closing;
        controlledAttack=winner.Entity;orderedAt=Time.time;
        attribution.Order(Id,attacking,winner.Entity,defending,Time.unscaledTime);
        Record.Event("attack",$"actor={Id} selected=true target={winner.Entity} hp={startHealth:0.00} range={range:0.0} distance={nearest:0.00} melee={closing} repeat={samePress} moving={movingShot}");
        return true;
    }
}
