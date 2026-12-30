using System;
using System.Collections.Generic;
using KingArt.BattleLib;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Entities;
using KingArt.BattleLib.Factions;
using Princeps.Sunreach;
using Princeps.Transit;
using static Princeps.Sunreach.Metric;
using V=System.Numerics.Vector3;
using Troop=KingArt.BattleLib.Entities.Unit;
using Seats=Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Factions.BattleSlotId>;

namespace Princeps.Ground;

// The gun can only operate in the private 1v1. It never looks up enemies
// through a debug observer or treats Guard sight as a proxy for Ork sight.
internal sealed partial class Contacts : IArmyFire
{
    readonly Seats rivals=new();
    BattleSlotId opposing;
    internal Func<int,bool> Embarked {get;set;}
    internal int TeamReads {get;private set;}
    internal int SightLost {get;private set;}
    internal int FieldKills {get;private set;}
    internal int FieldSurvivors {get;private set;}
    internal int FieldVeto {get;private set;}
    readonly record struct Identity(TrackId Key,int Index,long Serial);
    readonly Dictionary<int,Identity> known=new(128);
    uint nextIdentity;

    bool Sides(int team,out BattleSlotId from,out BattleSlotId enemy)
    {
        from=enemy=BattleSlotId.Neutral;
        if(!Active()||team!=1&&team!=-1)return false;
        var slots=battle._battleParticipantSystem;
        if(opposing<=BattleSlotId.Neutral)
        {
            rivals.Clear();
            slots.GetEnemiesBattleSlotIds(side,rivals,true,true);
            if(rivals.Count!=1)return false;
            opposing=rivals[0];
        }
        if(opposing<=BattleSlotId.Neutral||!slots.IsBattleSlotIdValid(opposing)||
           slots.GetFaction(opposing)!=Faction.Ork||!slots.IsEnemy(side,opposing)||!slots.IsEnemy(opposing,side))return false;
        from=team==1?side:opposing;
        enemy=team==1?opposing:side;
        return true;
    }

    bool Exposed(int id,BattleSlotId from,BattleSlotId enemy,out Troop u,out DamageModel hp)
    {
        u=null;
        hp=null;
        var owners=battle._battleParticipantSystem;
        if(id<=0||!owners.HasBattleSlotId(id,enemy)||!Visible(id)||
           !battle._unitSystem.TryGetUnit(id,out Troop entity)||entity==null||entity.EntityId!=id||
           entity.BattleSlotId!=enemy||!entity.IsActive||entity.IsMarkedForDelayedDeath||
           entity.MemberCount<1||entity.MemberCount>64||Embarked?.Invoke(id)==true||
           Battle.ReserveSystem!=null&&Battle.ReserveSystem.IsUnitInReserve(id)||
           Battle.UnitSystem.HasMemberInTransit(id)||entity.IsAnyModelInState(ModelState.InManableStructure)||
           entity.IsAnyModelInState(ModelState.StructureTransit)||entity.IsAnyModelInState(ModelState.NotDeployed))return false;
        var combat=Battle.CombatSystem;
        var model=entity.DamageModelId;
        TeamReads++;
        if(!combat.HasBattleSlotVision(from,model)){SightLost++;return false;}
        if(!combat.TryGetDamageModel(model,out var health)||health==null||health.EntityId!=id||
           !health.Enabled||!(health.CurrentHealth>0)||!float.IsFinite(health.CurrentHealth)||
           combat.IsInvulnerable(model)||health.CheckTemporaryImmortality(false))return false;
        u=entity;
        hp=health;
        return true;
    }

    static RailKind TypeOf(Troop unit)
    {
        var name=unit.Identifier??"";
        bool Is(string part)=>name.IndexOf(part,StringComparison.OrdinalIgnoreCase)>=0;
        if(Is("titan")||Is("gargant")||Is("stompa")||Is("castigator")||Is("warhound"))return RailKind.Titan;
        if(unit.FlyingType!=UnitFlyingType.Grounded)return RailKind.Aircraft;
        return unit.HasVehicleMember()?RailKind.Armour:unit.MemberCount>1?RailKind.Squad:RailKind.Unit;
    }

    bool Soldier(Troop unit,int team,int index,RailKind kind,bool register,out RailTarget contact)
    {
        contact=default;
        if(index<0||index>=unit.MemberCount)return false;
        int id=unit.EntityId;
        int member=unit.GetMemberEntityId(index);
        if(member<=0||!Member(unit,member)||
           !Battle.CombatSystem.TryGetDamageModelMemberId(member,out var segment)||
           Battle.CombatSystem.IsMemberAttached(segment)||
           !Battle.CombatSystem.GetDamageModelIdForMemberId(segment).Equals(unit.DamageModelId)||
           !battle._unitSystem.TryGetMemberPosition(id,index,out var position))return false;
        var p=Vectrics.Vector2DUtil.ToVector3(position,0);
        bool machine=unit.HasVehicleMember();
        float offset=machine?Math.Clamp(unit.UnitRadius*.68f,1.35f,18f):1.30f;
        p.y=World.Height(p.x,p.z)+offset;
        if(kind==RailKind.Aircraft)
        {
            var body=Control.Part(id,member,machine);
            if(!body)return false;
            p=body.position;
            p.y+=offset;
        }
        V mark=Number(p);
        if(!float.IsFinite(mark.LengthSquared()))return false;
        var key=new TrackId(id,member,unit.Pointer.ToInt64());
        if(!key.Valid)return false;
        if(!known.TryGetValue(member,out var seat)||seat.Key!=key)
        {
            if(!register||nextIdentity==uint.MaxValue)return false;
            seat=new(key,index,((long)member<<32)|++nextIdentity);
            known[member]=seat;
        }
        else if(seat.Index!=index)known[member]=seat=seat with{Index=index};
        contact=new(seat.Serial,-team,kind,mark,true);
        return true;
    }

    public void Search(int team,List<RailTarget> found)
    {
        int count=found.Count;
        try
        {
            if(!Sides(team,out var from,out var enemy))return;
            var ids=game.BattleView.UnitSystemActor.GetAllUnitEntityIDs();
            if(ids==null||ids.Count>4096)return;
            for(int i=0;i<ids.Count;i++)
            {
                if(!Exposed(ids[i],from,enemy,out var unit,out _))continue;
                var kind=TypeOf(unit);
                for(int j=0;j<unit.MemberCount;j++)
                    if(Soldier(unit,team,j,kind,true,out var mark))found.Add(mark);
            }
        }
        catch(Exception error)when(Record.ListRead(error))
        {
            found.RemoveRange(count,found.Count-count);
            Record.Changed("railgun search",error);
        }
    }

    bool Live(int team,in RailTarget old,out Troop unit,out DamageModel hp,out RailTarget fresh)
    {
        fresh=default;
        hp=null;
        unit=null;
        int member=(int)(old.Key>>32);
        if(old.Side!=-team||old.Key<=0||!old.Approved||!known.TryGetValue(member,out var seat)||
           seat.Serial!=old.Key||!Sides(team,out var from,out var enemy)||
           !Exposed(seat.Key.Unit,from,enemy,out unit,out hp)||unit.Pointer.ToInt64()!=seat.Key.Instance||
           TypeOf(unit)!=old.Kind)return false;
        int i=seat.Index;
        if(i>=unit.MemberCount||unit.GetMemberEntityId(i)!=member)
        {
            i=0;
            while(i<unit.MemberCount&&unit.GetMemberEntityId(i)!=member)i++;
        }
        return Soldier(unit,team,i,old.Kind,false,out fresh)&&fresh.Key==old.Key;
    }

    public bool Find(int team,in RailTarget old,out RailTarget fresh)
    {
        try{return Live(team,old,out _,out _,out fresh);}
        catch(Exception e)when(Record.ListRead(e)){fresh=default;return false;}
    }
}
