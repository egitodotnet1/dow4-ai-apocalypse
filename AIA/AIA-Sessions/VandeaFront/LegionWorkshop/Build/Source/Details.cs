// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Public landmarks only. Send a living squad that is already in the ordinary
// planner's command set. Keep a heavy weapon near each closed approach.
using System;
using System.Collections.Generic;
using KingArt.BattleLib;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Entities.Control;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Mounts=Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Combat.WeaponModelId>;
namespace NorthVandea;
internal sealed class Relief {
    // Certain mounted, beast and floating units inherit infantry simulation
    // parents. Their own unit identifier survives. Keep all combat rights,
    // including fire orders, separate from use of the physical switch.
    internal static bool OnFoot(string id)=>!string.IsNullOrEmpty(id)&&id is not (
        "unit_cha_marine_bike" or
        "unit_dae_fiends" or
        "unit_dae_flesh_hound" or
        "unit_dae_jugg" or
        "unit_dae_lost_soul");

    readonly record struct Detail(OperatorKey Unit,int Seen,int Changed,float Remaining);
    readonly Detail[] teams=new Detail[2];
    readonly Detail[] guns=new Detail[5];

    internal OperatorKey Crew(GateId id)=>teams[(int)id].Unit;
    internal OperatorKey Battery(int slot)=>guns[slot].Unit;
    internal void Drop(GateId id)=>teams[(int)id]=default;
    static bool Same(in OperatorKey key,int slot,in FileMember man)=>key.Squad==man.Entity&&key.Life==man.Life&&key.Slot==slot;
    internal static bool Engine(string key)=>WarCouncil.Machine(key);
    internal static bool Siege(string key)=>key is WarCouncil.Howitzer or "unit_cha_vindicator" or "unit_cha_baneblade" or "unit_cha_landraider"
        or "unit_cha_defiler" or "unit_cha_predator" or "unit_dae_defiler_nurgle" or "unit_dae_defiler_slaanesh"
        or "unit_dae_defiler_tzeentch" or "unit_dae_defiler_khorne";
    internal static GateId Face(int slot)=>slot==4?GateId.South:GateId.West;
    internal static GroundMark BatteryPoint(int slot)=>Lever.Along(Face(slot),slot switch{2=>-41,3=>-32,4=>-43,_=>-41},slot switch{2=>28,3=>-27,4=>-26,_=>28});
    // The old forward stop is inside the minimum range of the howitzer.
    // Its section deploys one bound farther back, clear of both controls.
    internal static GroundMark BatteryPoint(int slot,string unit)=>unit!=WarCouncil.Howitzer?BatteryPoint(slot):
        Lever.Along(Face(slot),-87.25f,slot switch{2=>31,3=>-26,4=>-30,_=>31});
    internal const float GunStop=7f;
    static bool Needs(in Front f,GateId id)=>f.Slot==1?f.Open(2+(int)id):!f.Open(2+(int)id)&&f.Secured(2+(int)id);
    static bool Suitable(in FileMember row,bool inside)=>row.Entity>0&&row.Life!=0&&(row.Mobile||row.Ours)&&
            row.Feet.Good&&inside==Shoulder.Inside(row.Feet);
    // If multiple slots can service the same relay, prefer the incumbent for
    // continuity. A lost, diverted or stationary detail releases the job.
    static Detail Pick(in Front f,GateId id,IReadOnlyList<FileMember> candidates,Detail old,
                       OperatorKey reserved,bool gun,int tick,int hz){
        if(!gun&&!Needs(f,id)||gun&&(f.Slot==1||f.West||f.South))return default;
        if(old.Unit.Good&&old.Unit.Slot!=f.Slot&&tick>=old.Seen&&tick-old.Seen<=12L*hz)return old;
        var lever=new Lever(id,f.Slot==1).At;
        bool frozen=old.Unit.Good&&tick>=old.Changed&&tick-old.Changed>65L*hz&&old.Remaining>10;
        Detail chosen=default;
        float best=float.PositiveInfinity;
        for(int i=0;i<candidates.Count;i++){
            var m=candidates[i];
            if(!Suitable(m,f.Slot==1)||Same(reserved,f.Slot,m)||Engine(m.Key)||
               (gun?!Siege(m.Key)||!RidgeBattle.CanCoverPost(f.Slot,m):!m.Line||!OnFoot(m.Key)))continue;
            float range=MathF.Sqrt(m.Feet.Distance2(gun?BatteryPoint(f.Slot,m.Key):lever));
            var key=new OperatorKey(f.Slot,m.Entity,m.Life,true);
            if(key==old.Unit&&!frozen){
                bool moved=range+4<=old.Remaining||range<=8;
                return new(key,tick,moved?tick:old.Changed,moved?range:old.Remaining);
            }
            // A backup does not displace a walking squad. If it is the only
            // one available it can retry after its existing native order ends.
            float rank=range+(key==old.Unit?10000:0);
            if(rank<best||rank==best&&m.Entity<chosen.Unit.Squad){
                best=rank;chosen=new(key,tick,tick,range);
            }
        }
        return chosen;
    }
    internal void Plan(in Front f,GateWatch gates,IReadOnlyList<FileMember> people,int tick,int hz){
        if(!f.Good||gates==null||tick<0||hz<=0)return;
        for(int i=0;i<2;i++){
            var id=(GateId)i;
            var stage=gates.Door(id);
            if(gates.Working(id).Active)continue;
            if(stage.Phase==GatePhase.Breached){teams[i]=default;continue;}
            // The courtyard and field are independent. A change of ownership
            // of a relay never orders a defender to use the outside control.
            if(f.Slot==1?stage.Phase!=GatePhase.Open:stage.Phase!=GatePhase.Sealed)continue;
            if(f.Slot>1&&id!=Face(f.Slot)){
                // Slot 3 can rescue an abandoned outlying detachment.
                if(f.Slot!=3||gates.Access(id)<100||teams[0].Unit.Slot==3)continue;
            }
            if(f.Slot>1&&!Needs(f,id)){
                if(teams[i].Unit.Slot!=1)teams[i]=default;
                continue;
            }
            var prior=teams[i];
            if(prior.Unit.Good&&(prior.Unit.Slot==1)!=(f.Slot==1))prior=default;
            teams[i]=Pick(f,id,people,prior,teams[1-i].Unit,false,tick,hz);
        }
        if(f.Slot>1)guns[f.Slot]=Pick(f,Face(f.Slot),people,guns[f.Slot],default,true,tick,hz);
    }
    internal bool Target(in Front f,in FileMember row,out GateId id,out bool battery){
        battery=false;id=GateId.West;
        if(!f.Good||!Suitable(row,f.Slot==1))return false;
        for(int i=0;i<2;i++)if(Same(teams[i].Unit,f.Slot,row)&&row.Line&&OnFoot(row.Key)&&Needs(f,(GateId)i)){
            id=(GateId)i;return true;
        }
        if(!Same(guns[f.Slot].Unit,f.Slot,row)||f.West||f.South)return false;
        id=Face(f.Slot);return battery=true;
    }
    internal void Direct(in Front f,in FileMember man,ref Aim intent,ref GroundMark target,ref float stop){
        if(!Target(f,man,out var id,out bool battery))return;
        intent=id==GateId.West?Aim.North:Aim.South;
        target=battery?BatteryPoint(f.Slot,man.Key):new Lever(id,f.Slot==1).At;
        stop=battery?GunStop:3f;
    }
}

// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Include in the private comparison only, in the NorthVandea namespace.
// Candidate screening does not grant fire permission or take control of a weapon.
internal sealed partial class RidgeBattle {
    readonly Mounts offerIds=new();
    internal static bool CanCoverPost(int slot,in FileMember member){
        if(!FieldService.Firing||slot<2||slot>4||!member.Feet.Good)return false;
        var run=FieldService.Current;
        if(run==null)return false;
        try{
            var b=Battle.Instance;
            if(!run.Matches(b)||!run.Bot(b,slot)||
                !Life(b,member.Entity,(Slot)slot,out var man)||man.Pointer!=member.Life||
                man.Identifier!=member.Key)return false;
            if(run.Gunning(Relief.Face(slot),new(slot,member.Entity,member.Life,true)))return true;
            var cs=b._combatSystem;
            var post=Relief.BatteryPoint(slot,member.Key);
            var face=Lever.Shot(Relief.Face(slot),post);
            if(!post.Good||!face.Good)return false;
            float distance=MathF.Sqrt(post.Distance2(face));
            if(!float.IsFinite(distance))return false;
            // This is only an estimate from the proposed stop, never a test of current sight.
            // Reserve the full stop circle plus a conservative offset to the current weapon.
            var ids=run.offerIds;
            ids.Clear();
            cs.FillEnabledWeaponIdsInto(member.Entity,WeaponIterationMode.IncludeMembers,ids,true);
            for(int i=0;i<ids.Count&&i<96;i++){
                var id=ids[i];
                if(id==WeaponModelId.Invalid||!cs.IsWeaponEnabled(id)||
                    (cs.GetWeaponType(id)&CombatInteractionType.Ranged)==0||!CanAim(cs,id))continue;
                var w=cs.GetWeapon(id);
                if(w==null||w.Pointer==IntPtr.Zero||w.ModelId!=id||!w.Enabled||
                    w.SourceUnitEntityId!=member.Entity&&w.ManagingEntityId!=member.Entity&&w.OwningEntityId!=member.Entity||
                    !float.IsFinite(w.MinRange+w.MaxRange)||w.MaxRange<=0||
                    w.HasTargets()||w.ExplicitTargetId!=DamageModelId.Invalid||
                    w.ExplicitTargetPosition?.IsSome==true)continue;
                var from=cs.GetWeaponPosition(id);
                float offset=MathF.Sqrt(member.Feet.Distance2(new(from.X,from.Y)));
                float slack=Relief.GunStop+offset;
                if(float.IsFinite(slack)&&MathF.Abs(w.MinRange)<=distance-slack&&w.MaxRange>=distance+slack)return true;
            }
            return false;
        }catch(Exception e){
            run.Warn("siege assignment",e);
            return false;
        }
    }
}
