using System;
using System.Collections.Generic;
using KingArt.BattleLib;
using KingArt.BattleLib.Entities;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.Public.Combat;
using KingArt.BattleLib.Combat;
using KingArt.GameLib;
using UnityEngine;
using Princeps.Sunreach;
using static Princeps.Sunreach.Metric;
using V=System.Numerics.Vector3;
using Shots=Princeps.Sunreach.Battery;
using Troop=KingArt.BattleLib.Entities.Unit;
using Structures=Assets.Code.Gameplay.Structures.StructureSystem;
using Ids=Il2CppSystem.Collections.Generic.List<int>;

namespace Princeps.Ground;

// There is no native Imperial Castigator on this profile. Record a neutral cause for
// this private actor and never debit another Guard unit's weapon or claim its kills.
internal sealed partial class Contacts
{
    readonly Game game;
    readonly Battle battle;
    readonly BattleSlotId side;
    readonly World field;
    readonly TempDamageSplitProvider split=new();
    readonly Ids structures=new();
    readonly List<Audit> pending=new();
    readonly record struct Audit(float When,int Unit,int Member,long Instance,int Count,int[] Peers);
    internal string Stop {get;private set;}="scanning";
    internal int Confirmed {get;private set;}
    internal int Wounds {get;private set;}
    internal int Missing {get;private set;}
    internal int Protected {get;private set;}
    internal int Buildings {get;private set;}
    internal int ContactsSeen {get;private set;}
    internal int Groups {get;private set;}
    internal int Redirected {get;private set;}

    internal Contacts(Game owner,World home)
    {
        game=owner;
        field=home;
        battle=Battle.Instance;
        side=game.LocalPlayerBattleSlotId;
        split.SetValues(1,0);
    }

    bool Active()=>game.IsBattleRunning&&!game.IsMultiplayerGame&&game.LocalPlayerBattleSlotId==side&&
        Battle.Instance?.Pointer==battle.Pointer&&ConquestLobby.Friendly(battle._battleParticipantSystem.GetFaction(side));

    bool Reject(string reason){Stop=reason;return false;}

    internal void Sight(V point,float metres=98,float seconds=2.2f)
    {
        if(!Active()||!float.IsFinite(point.LengthSquared()))throw new InvalidOperationException("Lost the local Guard lookout");
        if(metres is <=0 or >98 || seconds is <=0 or >2.2f || !float.IsFinite(metres+seconds))
            throw new ArgumentOutOfRangeException(nameof(metres));
        battle.RequestSpawnBeacon(Control.Plane(Point(point)),metres,seconds,side);
    }

    bool Visible(int id)
    {
        var view=game.BattleView.EntitySystemActor;
        return id>=0&&view.TryGetActor(id,out var e)&&e!=null&&e.Visible&&!e.InFogOfWar&&!e.IsNonTargetable&&
               view.IsVisible(id);
    }

    bool Squad(int id,out Troop body)
    {
        body=null;
        if(!Active()||!Visible(id)||!battle._unitSystem.TryGetUnit(id,out Troop u)||u==null||
            u.EntityId!=id||!u.IsActive||u.IsMarkedForDelayedDeath||u.MemberCount<=0||u.MemberCount>64||
            u.HasVehicleMember()||!battle._battleParticipantSystem.IsEnemy(side,u.BattleSlotId)||
            battle._battleParticipantSystem.GetFaction(u.BattleSlotId)!=Faction.Ork||
            Battle.ReserveSystem!=null&&Battle.ReserveSystem.IsUnitInReserve(id)||
            Battle.UnitSystem.HasMemberInTransit(id)||u.IsAnyModelInState(ModelState.StructureTransit)||
            u.IsAnyModelInState(ModelState.NotDeployed)||
            !Battle.CombatSystem.TryGetDamageModel(u.DamageModelId,out var model)||model==null||
            !model.Enabled||model.CurrentHealth<=0||Battle.CombatSystem.IsInvulnerable(u.DamageModelId))
            return false;
        body=u;
        return true;
    }

    static bool Member(Troop squad,int member)
    {
        return squad.TryGetMember(member,out var m)&&m!=null&&m.EntityId==member&&m.UnitEntityId==squad.EntityId&&
               !m.IsDead&&!m.IsDying&&Battle.CombatSystem.TryGetDamageModelMemberId(member,out var key)&&
               !Battle.CombatSystem.IsMemberDead(key);
    }

    bool Get(Troop squad,int rank,out Track target)
    {
        target=default;
        int id=squad.EntityId;
        int member=squad.GetMemberEntityId(rank);
        if(member<0||!Member(squad,member)||!battle._unitSystem.TryGetMemberPosition(id,rank,out var p))return false;
        var chest=Vectrics.Vector2DUtil.ToVector3(p,0);
        chest.y=World.Height(chest.x,chest.z)+1.3f;
        var key=new TrackId(id,member,squad.Pointer.ToInt64());
        target=new Track(key,ContactKind.Infantry,Number(chest),true,true,true,true);
        return target.Permitted;
    }

    internal bool Read(TrackId key,out Track target)
    {
        target=default;
        if(!key.Valid||!Squad(key.Unit,out var group)||group.Pointer.ToInt64()!=key.Instance)return false;
        for(int j=0;j<group.MemberCount;j++)
            if(group.GetMemberEntityId(j)==key.Member)
                return Get(group,j,out target)&&target.Key==key;
        return false;
    }

    internal void Sweep(List<Track> list)
    {
        list.Clear();
        try
        {
            var ids=game.BattleView.UnitSystemActor.GetAllUnitEntityIDs();
            for(int i=0;i<ids.Count;i++)
            {
                if(!Squad(ids[i],out var candidate))continue;
                Groups++;
                for(int j=0;j<candidate.MemberCount;j++)
                    if(Get(candidate,j,out var target))list.Add(target);
            }
            ContactsSeen+=list.Count;
        }
        catch(Exception e)when(Record.ListRead(e))
        {
            list.Clear();Record.Changed("contacts",e);
        }
    }

    static bool Blocks(Bounds box,Ray ray,float end)
    {
        var center=Number(box.center);
        var spread=Number(box.extents);
        V delta=Number(ray.origin)-center;
        V axis=Number(ray.direction);
        float low=0,high=end;
        bool Cut(float p,float v,float radius)
        {
            if(Math.Abs(v)<1e-7f)return MathF.Abs(p)<=radius;
            float a=(-radius-p)/v,b=(radius-p)/v;
            low=MathF.Max(low,MathF.Min(a,b));
            high=MathF.Min(high,MathF.Max(a,b));
            return high>=low;
        }
        return Cut(delta.X,axis.X,spread.X)&&Cut(delta.Y,axis.Y,spread.Y)&&Cut(delta.Z,axis.Z,spread.Z);
    }

    // Protect foundations without supplying a target, ID or position to the
    // weapon. The answer cannot authorize a shot or extend army sight.
    readonly System.Collections.Generic.List<UnityEngine.Bounds> footings=new();
    internal bool OpenSand(float x,float z)
    {
        for(int i=0;i<footings.Count;i++)
        {
            var b=footings[i];
            if(!Princeps.Transit.Sand.AwayFromFooting(x,z,b.center.x,b.center.z,b.extents.x,b.extents.z))return false;
        }
        return true;
    }
    internal bool ClearBase(in Princeps.Transit.Pit pit)
    {
        if(!Active())return false;
        var data=battle._structureSystem?.TryCast<Structures>();
        if(data==null)return false;
        structures.Clear();
        footings.Clear();
        data.GetStructuresEntityIds(structures);
        if(structures.Count>4096)return false;
        for(int i=0;i<structures.Count;i++)
        {
            if(!data.TryGetStructurePuppet(structures[i],out var b)||b==null)return false;
            var box=b.GetBounds();
            if(!float.IsFinite(box.center.sqrMagnitude+box.extents.sqrMagnitude)||
               !(box.extents.x>0&&box.extents.z>0))return false;
            footings.Add(box);
            float dx=Math.Max(0,Math.Abs(pit.Centre.X-box.center.x)-box.extents.x);
            float dz=Math.Max(0,Math.Abs(pit.Centre.Z-box.center.z)-box.extents.z);
            if(!(dx*dx+dz*dz>39*39))return false;
        }
        return true;
    }

    bool CoveredBySite(Ray ray,float end)
    {
        var sites=battle._structureSystem?.TryCast<Structures>();
        if(sites==null)return true;
        structures.Clear();
        sites.GetStructuresEntityIds(structures);
        for(int i=0;i<structures.Count;i++)
        {
            int id=structures[i];
            if(!sites.TryGetStructurePuppet(id,out var site)||site==null)continue;
            Buildings++;
            var box=site.GetBounds();
            if(Blocks(box,ray,end))
            {
                Protected++;
                return true;
            }
        }
        return false;
    }

    bool Intervening(Shots.Ray ray,float reach,TrackId contact)
    {
        var ids=game.BattleView.UnitSystemActor.GetAllUnitEntityIDs();
        for(int i=0;i<ids.Count;i++)
        {
            int id=ids[i];
            if(!Visible(id)||!battle._unitSystem.TryGetUnit(id,out Troop u)||u==null||
                !u.IsActive||u.IsMarkedForDelayedDeath)continue;
            for(int j=0;j<Math.Min(64,u.MemberCount);j++)
            {
                int member=u.GetMemberEntityId(j);
                if(id==contact.Unit&&member==contact.Member)continue;
                if(!battle._unitSystem.TryGetMemberPosition(id,j,out var pos))continue;
                var p=Vectrics.Vector2DUtil.ToVector3(pos,0);
                var to=Number(p)-ray.Origin;
                float xz=to.X*ray.Axis.X+to.Z*ray.Axis.Z;
                float side=to.X*ray.Axis.Z-to.Z*ray.Axis.X;
                if(xz< -5||xz>reach+5||Math.Abs(side)>5)continue;
                p.y=World.Height(p.x,p.z);
                if(u.HasVehicleMember())
                {
                    float size=Math.Clamp(u.UnitRadius,1.4f,6);
                    var center=Number(p)+V.UnitY*size*.68f;
                    if(ray.Error(center)<size&&V.Dot(center-ray.Origin,ray.Axis)<reach)return true;
                }
                else if(FireRules.Distance(ray,Number(p)+V.UnitY*1.29f)<reach)return true;
            }
        }
        return false;
    }

    internal bool Open(Track contact,Shots.Ray beam,float length)
    {
        if(!contact.Permitted||!Active()||!(length>.01f && length<660))return Reject("eligibility");
        try
        {
            if(CoveredBySite(new Ray(Point(beam.Origin),Point(beam.Axis)),length))return Reject("structure");
            var id=contact.Key;
            var model=Control.Part(id.Unit,id.Member,false);
            if(!field.ClearShot(beam.Origin,beam.Axis,length,null,model,out var cause))return Reject(cause);
            if(Intervening(beam,length,id))return Reject("body");
        }
        catch(Exception e)when(Record.ListRead(e)){return Reject("updating");}
        Stop="open";
        return true;
    }

    internal bool Impact(string name,Track intended,Shots.Ray beam,float length,float damage,float pierce)
    {
        var id=intended.Key;
        if(!Read(id,out var latest)||V.Distance(latest.Chest,intended.Chest)>.74f||
           FireRules.Distance(beam,latest.Chest)>length+.04f||!Open(latest,beam,length)||
           !Squad(id.Unit,out var unit)||!Member(unit,id.Member)||
           !Battle.CombatSystem.TryGetDamageModel(unit.DamageModelId,out var hp)||hp==null||
           hp.EntityId!=id.Unit||hp.CurrentHealth<=0||!(damage>0&&damage<=4000&&pierce>=0&&pierce<=1000))
            return false;
        var peers=new List<int>();
        for(int j=0;j<unit.MemberCount;j++)
        {
            int other=unit.GetMemberEntityId(j);
            if(other!=id.Member&&Member(unit,other))peers.Add(other);
        }
        int initial=unit.MemberCount;
        float before=hp.CurrentHealth;
        var cause=DamageCause.None;
        hp.ApplyHitDamageToMember(Control.Plane(Point(beam.Origin)),damage,pierce,0,
            split.Cast<KingArt.BattleLib.Systems.IManableStructureSystem.IDamageSplitProvider>(),
            DamageFlags.InvulnerabilitySaveAsDamageReduction,id.Member,ref cause);
        float after=hp.CurrentHealth;
        bool applied=after<before;
        Record.Event("impact",$"source={name} tick={battle.CurrentTick} unit={id.Unit} member={id.Member} identifier={unit.Identifier} faction=Ork range={length:f3} up={before:f2} down={after:f2} request={damage:f2} members={initial} applied={applied} credit=unassigned");
        if(applied)
        {
            Wounds++;
            pending.Add(new Audit(Time.time+.74f,id.Unit,id.Member,id.Instance,initial,peers.ToArray()));
        }
        return applied;
    }

    internal void Verify()
    {
        for(int j=pending.Count-1;j>=0;j--)
        {
            var a=pending[j];
            if(Time.time<a.When)continue;
            pending.RemoveAt(j);
            bool hit=false;
            int now=-1,otherLoss=0;
            if(Active()&&Visible(a.Unit)&&battle._unitSystem.TryGetUnit(a.Unit,out Troop unit)&&
               unit!=null&&unit.Pointer.ToInt64()==a.Instance)
            {
                now=unit.MemberCount;
                hit=!Member(unit,a.Member);
                foreach(int other in a.Peers)if(!Member(unit,other))otherLoss++;
                if(hit&&otherLoss==0)Confirmed++;
                if(!hit&&otherLoss>0)Redirected++;
            }
            else Missing++;
            Record.Event("casualty",$"unit={a.Unit} member={a.Member} lost={hit} count={a.Count}->{now} otherLoss={otherLoss} tracked={now>=0}");
        }
    }
}
