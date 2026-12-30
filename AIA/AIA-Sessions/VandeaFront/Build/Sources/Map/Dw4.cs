using System;
using System.Collections.Generic;
using KingArt.BattleLib;
using KingArt.BattleLib.BattlePlan;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.Messages.Public;
using KingArt.GameLib.Control;
using KingArt.Data;
using KingArt.GameCore;
using Structures=Assets.Code.Gameplay.Structures.StructureSystem;
using NativeWeapons=Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Combat.WeaponModelId>;

namespace NorthVandea;

// Optional adapter for the Lead's map builder. This library has no auto-entry, patch,
// GUI, network messages, file loader or construction spawner. Only call on a
// verified completion or an authenticated simulation order, never from drawing.
public sealed class Dw4Casemates
{
    private readonly IntPtr battle;
    private readonly Casemates controls=new();
    private int previousTick;
    private Dw4Casemates(Battle b) { battle=b.Pointer; previousTick=b.CurrentTick; }

    internal static bool Match(Battle b)
    {
        if (b==null || Battle.IsMultiplayerGame || b.CurrentTick<1 ||
            b._commandHandler?.TryCast<LocalCommandHandler>()==null ||
            b.GameMode!=GameMode.Default || (b.ScenarioModes & ScenarioModes.Skirmish)==0 ||
            b._outcomeSystem==null || b._outcomeSystem.GameIsEnding ||
            b._outcomeSystem.CurrentState==OutcomeSystemState.GameFinished) return false;
        var a=AppDomain.CurrentDomain;
        return b._scenarioConfig?.Identifier==Survey.Map &&
            a.GetData("aia.map.active") is true && (a.GetData("aia.atlas.id") as string)==Survey.Map &&
            (a.GetData("aia.north-vandea.survey") as string)==Survey.Geometry;
    }

    public static Dw4Casemates ForCurrentBattle()
    {
        var b=Battle.Instance;
        return Match(b) ? new Dw4Casemates(b) : null;
    }

    public OrderResult PaidCompletion(PaidSite ticket)
    {
        if (!Read(ticket.Tower,ticket.Entity,out var guns)) return OrderResult.InvalidSite;
        return controls.Commission(ticket,guns);
    }

    public OrderResult Power(int issuerSlot,int tower,int entity,bool on)
    {
        if (issuerSlot!=Survey.Defender) return OrderResult.WrongSlot;
        if (!Read(tower,entity,out var guns)) return OrderResult.InvalidSite;
        return controls.Order(issuerSlot,tower,entity,on,guns);
    }

    public bool Removed(int tower,int entity)
    {
        var b=Battle.Instance;
        if (!SameSession(b)) return false;
        var structures=b._structureSystem?.TryCast<Structures>();
        if (structures==null || structures._entityIdToStructureId.TryGetValue(entity,out _))
            return false;
        return controls.ForgetDestroyed(tower,entity);
    }

    private bool SameSession(Battle b)
    {
        if (!Match(b) || b.Pointer!=battle || b.CurrentTick<previousTick) return false;
        previousTick=b.CurrentTick;
        return true;
    }

    private bool Read(int tower,int entity,out List<IGunModel> guns)
    {
        guns=null;
        var b=Battle.Instance;
        if (entity<=0 || !SameSession(b) || b._combatSystem==null) return false;
        var st=b._structureSystem?.TryCast<Structures>();
        if (st==null || !st._entityIdToStructureId.TryGetValue(entity,out var sid) ||
            st.GetEntityId(sid)!=entity || st.GetIdentifier(sid)!=Survey.Structure ||
            !st.IsConstructionFinished(sid) || (int)st.GetBattleSlotId(sid)!=Survey.Defender)
            return false;
        var pos=st.GetStructurePosition(sid);
        if (!Survey.Matches(tower,pos.X,pos.Y)) return false;
        var combat=b._combatSystem;
        if (!combat.TryGetDamageModelId(entity,out var damage) ||
             combat.IsDead(damage,UnitAttachmentTargeting.Both)) return false;
        var keys=new NativeWeapons();
        combat.FillAllWeaponIdsInto(entity,WeaponIterationMode.IncludeMembers,keys,true);
        if (keys.Count==0) return false;
        guns=new List<IGunModel>(keys.Count);
        for (int i=0;i<keys.Count;i++)
        {
            var id=keys[i];
            var model=combat.GetWeapon(id);
            if (model==null || model.Pointer==IntPtr.Zero) return false;
            guns.Add(new Weapon(b,id,model.Pointer));
        }
        return true;
    }

    private sealed class Weapon : IGunModel
    {
        private readonly Battle b;
        private readonly WeaponModelId id;
        private readonly IntPtr pointer;
        public Weapon(Battle b,WeaponModelId id,IntPtr pointer)
        {
            this.b=b; this.id=id; this.pointer=pointer;
        }
        private WeaponModel Current()
        {
            var model=b._combatSystem.GetWeapon(id);
            if (model==null || model.Pointer!=pointer)
                throw new InvalidOperationException("Stale weapon instance");
            return model;
        }
        public long Instance=>pointer.ToInt64();
        public int DisableRequests=>Current()._disableRequestCount;
        public void Hold()
        {
            Current();
            b._combatSystem.DisableWeapon(id);
        }
        public void Release()
        {
            Current();
            b._combatSystem.EnableWeapon(id);
        }
    }
}

