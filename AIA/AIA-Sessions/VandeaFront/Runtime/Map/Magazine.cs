// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using KingArt.BattleLib;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Conditions;
using KingArt.BattleLib.Construction;
using KingArt.BattleLib.Navigation;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Resources;
using KingArt.BattleLib.Systems;
using Vectrics;
using Ids=Il2CppSystem.Collections.Generic.List<int>;
using Costs=Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<KingArt.BattleLib.Resources.ResourceCost>;
using Grid=KingArt.BattleLib.Spatial.SpatialSystem;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Structures=Assets.Code.Gameplay.Structures.StructureSystem;

namespace NorthVandea;

// All native reads here run on the owning simulation thread. Nothing calls
// PlaceConstructionSiteAction or pays for, completes, moves or repairs a building.
internal sealed class Magazine {
    internal const string Pattern="bdg_am_mars_pattern_s1";
    internal const string Offer="con_modkit_imperialguard_"+Survey.Structure;
    internal const string SurveyKey="aia.north-vandea.gunfloor";
    const Slot Guard=(Slot)Survey.Defender;
    readonly Ids own=new(),sentries=new();
    readonly Crossing access=new();
    internal Structures Site {get;private set;}
    bool mars;
    internal static bool Local(Battle b){
        var player=b._battleParticipantSystem;
        return player!=null&&player.LocalBattleSlotId==Guard&&player.DoesBattleSlotHaveValidOperator(Guard)&&
            !player.IsBattleSlotRemoved(Guard)&&!player.HasAIOperator(Guard)&&(int)player.GetFaction(Guard)==5;
    }
    internal static int Footing(){
        object v=AppDomain.CurrentDomain.GetData(SurveyKey);
        return v is int bits&&bits>0&&bits<(1<<Survey.Count)?bits:0;
    }
    static bool Price(Costs cost){
        if(cost==null||cost.Length<1||cost.Length>20)return false;
        double r=0,p=0;
        for(int k=0;k<cost.Length;k++){
            var item=cost[k];
            if(!float.IsFinite(item.Amount)||item.Amount<0)return false;
            if(item.Amount==0)continue;
            if(item.TypeOfResource==ResourceType.Requisition)r+=item.Amount;
            else if(item.TypeOfResource==ResourceType.Power)p+=item.Amount;
            else return false;
        }
        return r==Survey.Requisition&&p==Survey.Power;
    }
    internal bool Alive(Battle b,int id)=>b._combatSystem!=null&&
          b._combatSystem.TryGetDamageModelId(id,out var hit)&&!b._combatSystem.IsDead(hit,UnitAttachmentTargeting.Both);

    internal bool Begin(Battle b){
        Site=b._structureSystem?.TryCast<Structures>();
        own.Clear();mars=false;
        if(Site==null||Site._entityIdToStructureId==null||Site._structureStates==null)return false;
        Site.GetBattleSlotStructuresEntityIds(Guard,own);
        for(int i=0;i<own.Count;i++){
            int id=own[i];
            if(!Site._entityIdToStructureId.TryGetValue(id,out var key)||Site.GetEntityId(key)!=id||
               Site.GetBattleSlotId(key)!=Guard||Site.GetIdentifier(key)!=Pattern||
               !Site.IsConstructionFinished(key)||!Alive(b,id))continue;
            mars=true;
            break;
        }
        return true;
    }
    internal int Anchor(int tower){
        int match=0;
        for(int i=0;i<own.Count;i++){
            int id=own[i];
            if(id<=0||!Site._entityIdToStructureId.TryGetValue(id,out var key)||
               Site.GetEntityId(key)!=id||Site.GetBattleSlotId(key)!=Guard||Site.GetIdentifier(key)!=Survey.Structure)continue;
            var p=Site.GetStructurePosition(key);
            if(!Survey.Matches(tower,p.X,p.Y))continue;
            if(match!=0&&match!=id)return -1;
            match=id;
        }
        return match;
    }
    internal readonly record struct Observation(bool Missing,bool Ok,nint Address,StructurePhase Phase,bool Paid,
           float X,float Z,int Percent);
    internal Observation Read(Battle b,int tower,int id){
        if(!Site._entityIdToStructureId.TryGetValue(id,out var key))return new(true,false,0,default,false,0,0,0);
        if(id<=0||Site.GetEntityId(key)!=id||Site.GetBattleSlotId(key)!=Guard||Site.GetIdentifier(key)!=Survey.Structure)return default;
        var point=Site.GetStructurePosition(key);
        if(!Survey.Matches(tower,point.X,point.Y))return default;
        var row=Site._structureStates[key];
        if(row==null||row.Pointer==IntPtr.Zero||row.EntityId!=id||row.BattleSlotId!=Guard)return default;
        var phase=row.CurrentPhase;
        bool done=Site.IsConstructionFinished(key);
        if(done!=(phase==StructurePhase.FinishedStructure)||done&&!Alive(b,id))return default;
        var info=row.SharedState;
        float need=info.NecessaryPointsForNextPhase,remain=info.RemainingPointsUntilNextPhase;
        int progress=need>0&&float.IsFinite(need+remain)?
            Math.Clamp((int)((1f-remain/need)*100),0,99):0;
        return new(false,true,row.Pointer,phase,Price(row.PaidResources),point.X,point.Y,done?100:progress);
    }
    internal string Quote(Battle b,int tower,out ConstructionOptionId option){
        option=ConstructionOptionId.Invalid;
        if((Footing()&(1<<(tower-1)))==0)return "Deck not certified";
        if(!mars)return "Complete Mars Pattern first";
        var build=b._constructionSystem;
        if(build==null||!build.TryGetConstructionOptionId(Offer,Guard,out option)||option==ConstructionOptionId.Invalid||
           !build.TryGetConstructionOption(Guard,option,out var model)||model==null||model.Identifier!=Offer||
           model.StructureIdentifier!=Survey.Structure||model.ModelId!=option)return "Magnus order unavailable";
        if(model.Hidden||model.Status!=ConstructionOptionModel.ConstructionOptionStatus.Visible||
           model.ConditionsModelId!=ConditionsModelId.Invalid&&
           b._conditionSystem?.IsConditionValid(model.ConditionsModelId)!=true)return "Check building requirements";
        if(!Price(model.BuildCost))return "Check native construction price";
        var wallet=b._resourceSystem;
        if(wallet==null)return "Resources unavailable";
        float req=wallet.GetResource(Guard,ResourceType.Requisition),power=wallet.GetResource(Guard,ResourceType.Power);
        if(!float.IsFinite(req+power)||req<Survey.Requisition||power<Survey.Power)return "Insufficient resources";
        return Anchor(tower)==0?null:"Already placed";
    }
    // Require current sight from a living local unit or building before asking
    // about occupancy. No disclosure of blocking entities or their locations.
    bool Eyes(Battle b,Vector2D to){
        if(b._unitSystem==null||b._combatSystem==null||b._spatialSystem==null)return false;
        bool Sees(int id,Vector2D p,float distance){
            float dx=p.X-to.X,dz=p.Y-to.Y;
            return distance>0&&float.IsFinite(distance+dx+dz)&&dx*dx+dz*dz<=distance*distance&&
                   Alive(b,id)&&b._spatialSystem.HasLineOfSight(id,distance,Grid.LineOfSightHeight.None,
                       0,to,Grid.LineOfSightHeight.None);
        }
        for(int i=0;i<own.Count;i++){
            int id=own[i];
            if(Site._entityIdToStructureId.TryGetValue(id,out var key)&&Site.GetEntityId(key)==id&&
               Site.GetBattleSlotId(key)==Guard&&Site.IsConstructionFinished(key)&&
               Sees(id,Site.GetStructurePosition(key),Site.GetVisionRange(key)))return true;
        }
        sentries.Clear();
        b._unitSystem.GetBattleSlotUnitsEntityIds(Guard,sentries);
        for(int i=0;i<sentries.Count;i++){
            int id=sentries[i];
            if(b._unitSystem.TryGetUnit(id,out KingArt.BattleLib.Entities.Unit u)&&u!=null&&u.EntityId==id&&
               u.MemberCount>0&&u.BattleSlotId==Guard&&Sees(id,u.Position,b._combatSystem.GetVisionRange(id)))return true;
        }
        return false;
    }
    internal string Placement(Battle b,int tower,out Vector2D centre){
        var at=Survey.Seat(tower);
        float x=(float)at.X,z=(float)at.Z;
        centre=new(){X=x,Y=z};
        if(!Eyes(b,centre))return "Bring the deck into view";
        var nav=b._navigationSystem;
        if(nav==null||!nav.IsLegalPosition(centre,NavMeshType.Ground))return "No clear building site";
        for(int k=0;k<32;k++){
            float az=k*(MathF.PI/16),s=MathF.Sin(az),c=MathF.Cos(az);
            var edge=new Vector2D{X=x+11.8f*c,Y=z+11.8f*s};
            if(!nav.IsLegalPosition(edge,NavMeshType.Ground))return "No clear building site";
            var hit=nav.Raycast(centre,edge,0,false);
            float dx=hit.X-edge.X,dz=hit.Y-edge.Y;
            if(!float.IsFinite(dx+dz)||dx*dx+dz*dz>.0004f)return "No clear building site";
        }
        return access.Intersects(b,new(x-11.8f,z-11.8f,x+11.8f,z+11.8f))==false?null:"No clear building site";
    }
    internal void Request(Battle b,ConstructionOptionId option,Vector2D centre)
        =>b.RequestStartConstruction(Guard,option,centre,0f,false);
}
