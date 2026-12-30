using System;
using KingArt.BattleLib;
using KingArt.BattleLib.Control;
using KingArt.BattleLib.Factions;
using Princeps.Field;
using UnityEngine;
using Members=Il2CppSystem.Collections.Generic.List<int>;

namespace Princeps.Ground;

internal sealed partial class Control
{
    int assisting=-1,objective=-1;
    float reviewAt;
    string helpTask;
    long involved;
    internal string Activity=>escort.Unit>0 && (assisting<0 || assisting==escort.Unit)?rangeToEscort:
        assisting<0?"SUPPORT":helpTask??"SUPPORT";
    internal int Taking=>Assistance?objective:-1;
    bool gotPoint;
    internal bool CaptureSeen=>gotPoint;
    void ClearSupportView()
    {
        assisting=objective=-1;
        helpTask=null;involved=0;gotPoint=false;
        ReleaseEscort("reset");
    }
    Vector3 pointBefore;
    string pointModel;
    float ourProgress;
    readonly Members holdCheck=new();
    int grace;
    int OwnedObjective()
    {
        if(ourProgress<=0 || pointModel==null) return -1;
        // A captured node may be replaced. Recheck only structures on our own roster.
        var building=battle._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>();
        var sight=game.BattleView.EntitySystemActor;
        if(building==null || sight==null) return -1;
        holdCheck.Clear();
        building.GetBattleSlotStructuresEntityIds(slot,holdCheck);
        for(int i=0;i<holdCheck.Count;i++)
        {
            int key=holdCheck[i];
            if(!building._entityIdToStructureId.TryGetValue(key,out var structure) ||
                building.GetBattleSlotId(structure)!=slot || !sight.TryGetActor(key,out var shown) || shown==null ||
                shown.InFogOfWar || !shown.Visible || !sight.IsVisible(key) || shown.BattleSlotId!=slot) continue;
            var p=WorldPos(building.GetStructurePosition(structure));
            var delta=p-pointBefore;delta.y=0;
            if(!(delta.sqrMagnitude<.49f)) continue;
            string kind=building.GetIdentifier(structure);
            if(Record.Inspect) Record.Event("pointReadback",$"old={objective} new={key} model={kind} previous={pointModel} owner={(int)shown.BattleSlotId} range={delta.magnitude:0.000}");
            if(key==objective || kind==pointModel ||
                kind!=null && pointModel.Contains("powernode") && kind.Contains("powernode")) return key;
        }
        return -1;
    }
    void Secured(int key)
    {
        gotPoint=true;
        Tell("Point secured    "+TitleForSupport(assisting),2.5f);
        Record.Event("captured",$"entity={objective} responder={assisting} owner={(int)slot} selected={Id} visibility=confirmed current={key}");
    }

    bool PointFeedback()
    {
        if(objective<0 || !Assistance || !Valid()) return false;
        int oursNow=OwnedObjective();
        if(oursNow>=0) { Secured(oursNow);return false; }
        var sight=game.BattleView.EntitySystemActor;
        var zone=Battle.ConquerSystem;
        if(zone==null || sight==null || !sight.TryGetActor(objective,out var model) || model==null ||
           model.InFogOfWar || !model.Visible || !sight.IsVisible(objective)) return false;
        if(model.BattleSlotId==slot)
        {
            Secured(objective);
            return false;
        }
        if(model.BattleSlotId!=BattleSlotId.Neutral || !zone.IsConquerable(objective,out var handle)) return false;
        bool ours=zone.IsBeingConquered(objective) && zone.GetProgressBattleSlotId(handle)==slot;
        if(ours)
        {
            ourProgress=Math.Clamp(zone.GetConquerProgress(handle,false),0,1);
            helpTask=$"CAPTURING  {MathF.Floor(ourProgress*100):0}%";
        }
        else helpTask="TO POINT";
        if(Record.Inspect) Record.Event("captureProgress",$"point={objective} actor={assisting} local={ours} reported={zone.GetConquerProgress(handle,false):0.000} owner={(int)model.BattleSlotId}");
        return ours;
    }
    string TitleForSupport(int key)=>Local(key,out var troop)?Title(troop.Identifier):"SUPPORT";
    float nextEscort;
    Vector3 sentFrom;
    void Progress(float time)
    {
        if(assisting<0 || time<reviewAt) return;
        reviewAt=time+2;
        if(!Local(assisting,out var responder) || selection.IsSelected(assisting) || responder.Pointer.ToInt64()!=involved)
        {
            assisting=objective=-1;
            return;
        }
        bool active=Battle.OrderSystem.HasActiveOrder(assisting);
        bool queued=Battle.OrderSystem.HasQueuedOrder(assisting);
        bool working=objective>=0 && Battle.ConquerSystem.IsOrderedToConquer(assisting);
        bool taking=PointFeedback();
        float travel=Vector3.Distance(sentFrom,WorldPos(responder.Position));
        Record.Event("supportResult",$"receiver={assisting} capture={objective} working={working} active={active} queued={queued} manual={Id} travel={travel:0.00}");
        if(!gotPoint && objective>=0 && ourProgress>.65f && !working && !taking && grace++<6)
        {
            helpTask="CHECKING POINT";
            reviewAt=time+.35f;
            return;
        }
        if(gotPoint && objective>=0 || !active && !queued && !working && !taking) assisting=objective=-1;
    }
    // One idle squad can close the gap behind an advancing player. This ends at a fixed, already occupied route.
    void Reinforce(World field,Vector3 here,float now)
    {
        if(now<nextEscort || assisting>=0 || escort.Unit>0 || !Assistance || !Valid())return;
        nextEscort=now+2.5f;
        candidates.Clear();battle._unitSystem.GetBattleSlotUnitsEntityIds(slot,candidates);
        float best=float.MaxValue;
        int choice=-1;
        Vector3 rally=default;
        long address=0;
        for(int i=0;i<candidates.Count;i++)
        {
            int id=candidates[i];
            if(id==Id || selection.IsSelected(id) || !Local(id,out var squad) || !Support.Infantry(squad.Identifier)) continue;
            var start=WorldPos(squad.Position);
            var delta=here-start;delta.y=0;
            float distance=delta.magnitude;
            if(!Idle(squad,distance,now) || distance>=best ||
               !Support.Close(distance,out float advance)) continue;
            var to=start+delta.normalized*advance;
            if(!field.Ground(to.N(),out _) || !field.Ground(Vector3.Lerp(start,to,.5f).N(),out _)) continue;
            best=distance;choice=id;rally=to;address=squad.Pointer.ToInt64();
        }
        if(choice<0 || !Valid() || !Assistance || !Local(choice,out var actual) || selection.IsSelected(choice) ||
           actual.Pointer.ToInt64()!=address || !Idle(actual,best,now)) return;
        sentFrom=WorldPos(actual.Position);
        var one=new Members();one.Add(choice);
        Battle.OrderSystem.AddAttackMoveToOrder(one,Plane(rally),OrderExecutionType.Queue);
        assisting=choice;objective=-1;reviewAt=now+.31f;involved=address;helpTask="ESCORT";
        bool walking=!Vehicle && escort.Start(Id,choice,address,now,here.N());
        considered[choice]=now+(walking?1.65f:14);
        nextEscort=now+9;
        if(walking && Record.Inspect)Record.Event("escortStart",
            $"pilot={Id} responder={choice} from={sentFrom.N()} at={here.N()} range={best:0.00}");
        Record.Event("supportOrder",$"pilot={Id} responder={choice} orders=0 reinforcement=true origin={sentFrom} rally={rally}");
    }
    // Only aggregate rejection reasons in test profiles. Never report a hidden point's identity or location.
    enum Availability { Unknown, Unseen, Held, Closed, Occupied, Missing, Ready }
    bool OpenObjective(int id,out Vector3 position)=>InspectObjective(id,out position)==Availability.Ready;
    Availability InspectObjective(int id,out Vector3 position)
    {
        position=default;
        var sight=game.BattleView.EntitySystemActor;
        var zone=Battle.ConquerSystem;
        if(id<0 || sight==null || zone==null || !sight.TryGetActor(id,out var item) || item==null)
            return Availability.Unknown;
        if(item.InFogOfWar || !item.Visible || !sight.IsVisible(id)) return Availability.Unseen;
        if(item.BattleSlotId!=BattleSlotId.Neutral) return Availability.Held;
        if(!zone.IsConquerable(id) || !zone.IsConqueringPossible(id,slot)) return Availability.Closed;
        sent.Clear();
        if(zone.IsBeingConquered(id) || zone.IsOrderedToBeConquered(id,sent)) return Availability.Occupied;
        if(!Battle.SpatialSystem.TryGetPosition(id,out var point)) return Availability.Missing;
        position=WorldPos(point);
        return float.IsFinite(position.sqrMagnitude)?Availability.Ready:Availability.Missing;
    }

    void Secure(World field,Vector3 home,Vector3 here,float time)
    {
        if(time<nextObjective || !Assistance || !Bound || !Valid() || Battle.ConquerSystem==null) return;
        nextObjective=time+4.8f;
        var zone=Battle.ConquerSystem;
        objectives.Clear();zone.GetConquerableEntityIds(slot,objectives);
        var inspected=Record.Inspect?new int[7]:null;
        candidates.Clear();battle._unitSystem.GetBattleSlotUnitsEntityIds(slot,candidates);
        int to=-1,receiver=-1;
        long identity=0;
        float best=float.MaxValue;
        for(int j=0;j<objectives.Count;j++)
        {
            int site=objectives[j];
            if(orderedPoints.TryGetValue(site,out var when) && when>time) continue;
            var status=InspectObjective(site,out var at);
            if(inspected!=null) inspected[(int)status]++;
            if(status!=Availability.Ready) continue;
            float toHome=Vector3.Distance(at,home),toLead=Vector3.Distance(at,here);
            if(Record.Inspect) Record.Event("neutral",$"point={site} model={zone.GetConquerableIdentifier(site)} visible=true position={at} toBase={toHome:0.0} toPlayer={toLead:0.0}");
            if(Math.Min(toHome,toLead)>Support.NearbyPoint) continue;
            for(int k=0;k<candidates.Count;k++)
            {
                int id=candidates[k];
                if(id==Id || id==escort.Unit || selection.IsSelected(id) || !Local(id,out var u) || !Support.Infantry(u.Identifier) ||
                   !zone.CanConquer(id) || zone.IsOrderedToConquer(id)) continue;
                var start=WorldPos(u.Position);
                float near=Math.Min(Vector3.Distance(start,here),Vector3.Distance(start,home));
                float distance=Vector3.Distance(start,at);
                bool reach=Support.Objective(true,true,true,true,distance,toHome,toLead);
                bool idle=reach && Idle(u,near,time);
                bool path=idle && field.Ground(Vector3.Lerp(start,at,.56f).N(),out _);
                if(Record.Inspect && near<=Support.EscortRadius)
                    Record.Event("candidatePoint",$"unit={id} point={site} toPoint={distance:0.00} near={near:0.00} reach={reach} idle={idle} path={path}");
                if(!path) continue;
                float score=distance+.22f*toHome+.14f*toLead;
                if(score>=best) continue;
                best=score;to=site;receiver=id;identity=u.Pointer.ToInt64();
            }
        }
        if(inspected!=null) Record.Event("orders",$"opportunities={objectives.Count} pilot={Id} unknown={inspected[0]} unseen={inspected[1]} held={inspected[2]} closed={inspected[3]} occupied={inspected[4]} missing={inspected[5]} ready={inspected[6]}");
        if(receiver<0 || !Valid() || !Assistance || !OpenObjective(to,out var dest) || selection.IsSelected(receiver) ||
           !Local(receiver,out var actor) || actor.Pointer.ToInt64()!=identity || zone.IsOrderedToConquer(receiver) ||
           !zone.CanConquer(receiver)) return;
        var origin=WorldPos(actor.Position);
        if(!Idle(actor,Math.Min(Vector3.Distance(origin,here),Vector3.Distance(origin,home)),time)) return;
        var one=new Members();one.Add(receiver);
        pointBefore=dest;ourProgress=0;grace=0;
        pointModel=zone.GetConquerableIdentifier(to);
        Battle.OrderSystem.AddConquerOrder(one,to,OrderExecutionType.Queue);
        assisting=receiver;objective=to;reviewAt=time+.30f;sentFrom=origin;involved=identity;helpTask="TO POINT";gotPoint=false;
        considered[receiver]=time+22;
        orderedPoints[to]=time+22;
        nextObjective=time+8;
        Record.Event("supportOrder",$"pilot={Id} responder={receiver} neutral={to} position={dest} orders=0 capture=true");
    }
}
