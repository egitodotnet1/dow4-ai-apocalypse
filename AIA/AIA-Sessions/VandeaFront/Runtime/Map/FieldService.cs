// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Local skirmish only. Order filters are before production and all payment hooks.
// No production completion, queue cancellation, refunds, spawns or save edits.
using System;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using KingArt.BattleLib;
using KingArt.BattleLib.Control;
using KingArt.BattleLib.Control.Commands;
using KingArt.BattleLib.Production;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Ids=Il2CppSystem.Collections.Generic.List<int>;
using Log=DoW4AIAMap.Plugin;

namespace NorthVandea;
internal enum Shutters { Waiting,Arming,Ready,Clear }
internal sealed record RidgeView(IntPtr Battle,long Generation,int Tick,int Hz,int Local,
         int Friendly,int Occupied,Shutters Status,Leaves Leaves,string Notice,int NoticeUntil,WallView Magnus=null);
internal sealed record LocalOrder(long Generation,int Issued,int Slot,GateId Gate);

internal static partial class FieldService {
    internal const string MotionKey="aia.north-vandea.leaves";
    static RidgeBattle active;
    static long round;
    internal static RidgeBattle Current=>Volatile.Read(ref active);
    static bool paired;
    static readonly Harmony hooks=new("aia.northvandea.field");
    internal static void Install(){
        try{
            void Hook(Type owner,string method,Type[] args,string name,bool after=false){
                var target=AccessTools.DeclaredMethod(owner,method,args);
                if(target==null)throw new MissingMethodException(owner.Name,method);
                var local=new HarmonyMethod(typeof(FieldService),name){priority=after?Priority.Last:Priority.First};
                if(after)hooks.Patch(target,postfix:local);else hooks.Patch(target,prefix:local);
            }
            Hook(typeof(Battle),"FinalizeGameStart",new[]{typeof(bool)},nameof(Start),true);
            Hook(typeof(Battle),"ComputeTick",new[]{typeof(int)},nameof(AfterTick),true);
            Hook(typeof(Battle),"Dispose",Type.EmptyTypes,nameof(Finish));
            Hook(typeof(Battle),"RequestStartProduction",new[]{typeof(int),typeof(Slot),typeof(ProductionOptionId)},nameof(Request));
            Hook(typeof(Battle),"RequestStartReserveProduction",new[]{typeof(Slot),typeof(ProductionOptionId)},nameof(Reserve));
            Hook(typeof(StartProductionCommandExecutor),"Execute",new[]{typeof(StartProductionCommand)},nameof(Human));
            Hook(typeof(StartReserveProductionCommandExecutor),"Execute",new[]{typeof(StartReserveProductionCommand)},nameof(ReserveHuman));
            Hook(typeof(SetRestorationProductionUnitCommandExecutor),"Execute",new[]{typeof(SetRestorationProductionUnitCommand)},nameof(Replacement));
            var pack=AccessTools.TypeByName("DoW4UAPort.ResearchTuner");
            if(pack!=null)Hook(pack,"MayStart",new[]{typeof(Slot),typeof(ProductionOptionId)},nameof(Planner));
            paired=true;
            Log.L.LogInfo("North Vandea • site and gate orders available");
        }catch(Exception ex){
            paired=false;
            try{hooks.UnpatchSelf();}catch(Exception e){Log.L.LogWarning("North Vandea cancellation "+e.Message);}
            Log.L.LogError("North Vandea siege disabled "+ex);
        }
    }
    internal static bool Authenticated(){
        var state=AppDomain.CurrentDomain;
        return (state.GetData(FieldIdentity.Token) as string)==Survey.Geometry&&
            state.GetData("aia.map.active")is true&&(state.GetData("aia.atlas.id")as string)==Survey.Map;
    }
    internal static void Forget(){
        var previous=Interlocked.Exchange(ref active,null);
        if(previous!=null)previous.Retire();
        AppDomain.CurrentDomain.SetData(MotionKey,null);
    }
    static void Start(Battle __instance,bool __0){
        Forget();
        if(!paired||__0||__instance==null||__instance._isMultiplayerGame||!Authenticated())return;
        try{
            if(__instance._scenarioConfig?.Identifier!=Survey.Map)return;
            Campaign();
            int hz=SimulationConversionUtil.SecondsToTicks(1f);
            if(hz<1||hz>300)throw new InvalidOperationException("unsupported simulation clock");
            var run=new RidgeBattle(__instance,Interlocked.Increment(ref round),hz);
            Volatile.Write(ref active,run);
            Log.L.LogInfo("North Vandea • starting authenticated local siege, "+hz+" Hz");
        }catch(Exception e){Log.L.LogError("North Vandea map start "+e);}
    }
    static void Finish(Battle __instance){
        if(Current is { } run&&run.Matches(__instance)){
            run.Clean(__instance);Forget();
        }
    }
    static void AfterTick(Battle __instance){
        var run=Current;
        if(run==null||!run.Matches(__instance))return;
        try{run.Step(__instance);}
        catch(Exception e){run.Stop(__instance,"simulation",e);}
    }
    static bool Planner(Slot __0,ProductionOptionId __1,ref bool __result){
        if(Check(Battle.Instance,__0,__1))return true;
        __result=false;return false;
    }
    static bool Request(Battle __instance,Slot __1,ProductionOptionId __2)=>Check(__instance,__1,__2);
    static bool Reserve(Battle __instance,Slot __0,ProductionOptionId __1)=>Check(__instance,__0,__1);
    static bool Human(StartProductionCommand __0)=>__0==null||Check(Battle.Instance,__0.BattleSlotId,__0.ProductionOptionId);
    static bool ReserveHuman(StartReserveProductionCommand __0)=>__0==null||Check(Battle.Instance,__0.BattleSlotId,__0.ProductionOptionId);
    static bool Replacement(SetRestorationProductionUnitCommand __0)=>__0==null||Check(Battle.Instance,__0.BattleSlotId,__0.ProductionOptionId);
    static bool Check(Battle b,Slot slot,ProductionOptionId opt){
        var run=Current;
        if(run==null||!run.Matches(b)||(int)opt<0)return true;
        bool known=false;
        try{
            if(!Dw4Casemates.Match(b))return true;
            var system=b._productionSystem;
            if(system==null)return true;
            if(!system.TryGetActiveProductionOption(opt,out var order)||order==null)
                order=system.GetProductionOption(opt);
            if(Commissions.Titan(order?.Identifier)==null)return true;
            known=true;
            return run.Permits(b,slot)&&run.Admission(b,slot,order.Identifier);
        }catch(Exception ex){
            run.Warn("commission",ex);
            // Never block an unrecognized or ordinary paid order on a read failure.
            return !known;
        }
    }
}

internal sealed partial class RidgeBattle {
    readonly IntPtr world;
    readonly int hz;
    readonly long serial;
    readonly Ids anchors=new();
    readonly MusterSites scan=new();
    readonly Crossing traffic=new();
    int now=-1,siteDue,armAt;
    int noticeUntil,warnings,local;
    string notice;
    volatile bool retired;
    LocalOrder input;
    RidgeView readout;
    Shutters shutters;
    GateWatch watch;
    Dw4Gates road;
    Posts sites;
    Leaves shown=Leaves.Open;
    int previousAccess=-1;
    internal RidgeBattle(Battle battle,long generation,int rate){
        world=battle.Pointer;hz=rate;serial=generation;
    }
    internal RidgeView View=>retired?null:Volatile.Read(ref readout);
    internal void Retire(){retired=true;Interlocked.Exchange(ref input,null);Interlocked.Exchange(ref keyStroke,null);Volatile.Write(ref readout,null);}
    internal bool Matches(Battle b)=>!retired&&b!=null&&b.Pointer==world;
    internal void Warn(string label,Exception e){
        if(Interlocked.Increment(ref warnings)<6)Log.L.LogWarning("North Vandea "+label+" • "+e.Message);
    }
    internal void Stop(Battle b,string label,Exception e){
        Warn(label,e);Clean(b);Retire();
    }
    internal void Clean(Battle b){
        RetireWall(b);ClearPassages(b);
    }
    void ClearPassages(Battle b){
        try{if(Matches(b))road?.Release(b);}catch(Exception fault){Warn("decommission",fault);}
        road=null;watch=null;
        if(ReferenceEquals(this,FieldService.Current))AppDomain.CurrentDomain.SetData(FieldService.MotionKey,null);
    }
    internal bool Signal(LocalOrder request){
        if(retired||request==null||request.Generation!=serial||request.Slot!=Survey.Defender)return false;
        return Interlocked.CompareExchange(ref input,request,null)==null;
    }
    static int Friends(Battle b,int who){
        var ps=b._battleParticipantSystem;var slot=(Slot)who;
        if(ps==null||who<1||who>4||!ps.DoesBattleSlotHaveValidOperator(slot)||ps.IsBattleSlotRemoved(slot))return 0;
        int mask=0;
        for(int i=1;i<=4;i++){
            Slot spot=(Slot)i;
            if(ps.DoesBattleSlotHaveValidOperator(spot)&&!ps.IsBattleSlotRemoved(spot)&&
               (i==who||ps.IsAlly(slot,spot)))mask|=1<<(i-1);
        }
        return mask;
    }
    Posts ReadPosts(Battle b,MusterSites scan,Ids anchors){
        var structures=b._structureSystem;
        if(structures==null)return default;
        scan.Begin();anchors.Clear();
        structures.GetStructuresEntityIds(anchors);
        for(int j=0;j<anchors.Count;j++){
            int entity=anchors[j];
            if(entity<=0||!structures.IsStructure(entity,out var sid))continue;
            var p=structures.GetStructurePosition(sid);
            if(!Near(p.X,p.Y))continue;
            var name=structures.GetIdentifier(sid);
            if(!MusterSites.IsPoint(name)||structures.GetEntityId(sid)!=entity)continue;
            int owner=(int)structures.GetBattleSlotId(sid);
            if(owner is >=1 and <=4&&b._battleParticipantSystem.IsBattleSlotRemoved((Slot)owner))owner=0;
            scan.Note(entity,name,p.X,p.Y,owner);
        }
        return scan.Resolve();
    }
    static bool Near(double x,double z){
        for(int i=1;i<=3;i++){
            var pos=Survey.Site(i);
            if(Math.Abs(x-pos.X)<4&&Math.Abs(z-pos.Z)<4)return true;
        }
        return false;
    }
    // Hold timers use the current native owner at every simulation tick.
    // Re-scan the full structure list less often to discover replacements.
    static Holder Refresh(Battle b,Holder prior){
        if(prior.Entity<=0)return default;
        var s=b._structureSystem;
        if(s==null||!s.IsStructure(prior.Entity,out var key)||s.GetEntityId(key)!=prior.Entity)return default;
        int owner=(int)s.GetBattleSlotId(key);
        return new(prior.Entity,owner is >=1 and <=4&&!b._battleParticipantSystem.IsBattleSlotRemoved((Slot)owner)?owner:0);
    }
    internal bool Permits(Battle b,Slot payer){
        int side=Friends(b,(int)payer);
        // A commission can be examined in nested command paths. Do not
        // mutate the simulation's scan scratch or reuse its previous verdict.
        var latest=ReadPosts(b,new MusterSites(),new Ids());
        if(latest.Permits(side))return true;
        if(b._battleParticipantSystem.LocalBattleSlotId==payer)
            Notify("Capture a gold site before placing a new Titan order.");
        return false;
    }
    void Notify(string message){notice=message;noticeUntil=now+hz*5;}
    void Fallback(Battle b,string why){
        Log.L.LogWarning("North Vandea passages set to open • "+why);
        ClearPassages(b);shutters=Shutters.Clear;shown=Leaves.Open;
    }
    void Gates(Battle b){
        if(shutters==Shutters.Clear)return;
        if(shutters==Shutters.Waiting){
            if(now<hz||!Dw4Gates.Feasible(b)){
                if(now>=5*hz)Fallback(b,"nonstandard lobby or no active passage system");
                return;
            }
            road=Dw4Gates.ForCurrentBattle((_,box)=>traffic.Intersects(b,box),
                (id,closed,revision)=>road!=null&&road.Witness(b,id,closed,revision));
            if(road==null||!road.BeginSeal()){Fallback(b,"initial passage not clear");return;}
            armAt=now;shutters=Shutters.Arming;
            return;
        }
        if(shutters==Shutters.Arming){
            if(now-armAt>hz*4||road.Suspended){Fallback(b,"mesh acknowledgement");return;}
            if(!road.BlockConfirmed(GateId.West)||!road.BlockConfirmed(GateId.South))return;
            if(road.IsOccupied(GateId.West)||road.IsOccupied(GateId.South)){Fallback(b,"occupied during seal");return;}
            watch=new GateWatch(road,hz,now);shutters=Shutters.Ready;
            Log.L.LogInfo("North Vandea • both sills confirmed by movement, ground ray and high sight shape");
        }
        if(!Dw4Gates.Feasible(b)){Fallback(b,"changed sides");return;}
        var ask=Interlocked.Exchange(ref input,null);
        watch.Step(now,sites,local!=Survey.Defender);
        if(ask!=null&&ask.Generation==serial&&ask.Issued<=now&&now-ask.Issued<=hz*2&&
           ask.Slot==local&&local==Survey.Defender){
            string side=ask.Gate==GateId.West?"West":"South";
            Notify(watch.Order(local,ask.Gate) switch{
                GateDirective.Lower=>side+" shutter lowering",
                GateDirective.Raise=>side+" passage locking",
                GateDirective.Waiting=>side+" passage occupied or moving",
                GateDirective.RelayHeld=>side+" circuit controlled from outside",
                _=>side+" shutter unavailable"
            });
        }
        if(road.Suspended||watch.Stalled){Fallback(b,"unresolved gate movement");return;}
        var frame=watch.Present();
        if(frame!=shown&&ReferenceEquals(this,FieldService.Current)){
            if(frame.West!=shown.West||frame.South!=shown.South)
                AppDomain.CurrentDomain.SetData(FieldService.MotionKey,frame.Motion());
            shown=frame;
        }
    }
    internal void Step(Battle b){
        if(b.CurrentTick<1||b.CurrentTick==now)return;
        if(b.CurrentTick<now||!Dw4Casemates.Match(b)){
            if(now>=1){Clean(b);Retire();}
            return;
        }
        now=b.CurrentTick;
        var ps=b._battleParticipantSystem;
        if(ps==null)return;
        local=(int)ps.LocalBattleSlotId;
        if(now>=siteDue){
            sites=ReadPosts(b,scan,anchors);
            siteDue=now+Math.Max(1,hz/3);
        }else sites=new(Refresh(b,sites.Vault),Refresh(b,sites.Temple),Refresh(b,sites.Snow));
        try{Gates(b);}catch(Exception e){Warn("gate check",e);Fallback(b,"clearance or revision error");}
        int friendly=sites.With(Friends(b,local)),occupied=sites.With(15);
        if(previousAccess!=friendly){
            Log.L.LogInfo($"North Vandea • tick {now} slot {local} friendly site mask {friendly} / {occupied}");
            previousAccess=friendly;
        }
        var magnus=Battery(b);
        Volatile.Write(ref readout,new RidgeView(world,serial,now,hz,local,friendly,occupied,shutters,shown,notice,noticeUntil,magnus));
    }
}
