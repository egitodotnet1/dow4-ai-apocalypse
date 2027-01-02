// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Private, single-player North Vandea only. One campaign drive for a real helper AI.
// The stock control system still resolves attacks, capturability, movement and sight.
using System;
using System.Reflection;
using HarmonyLib;
using KingArt.BattleLib;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Entities.Control;
using Vectrics;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Ids=Il2CppSystem.Collections.Generic.List<int>;
using Log=DoW4AIAMap.Plugin;

namespace NorthVandea;
internal static partial class FieldService {
    static FieldInfo controllingSlot,waveDue;
    static FieldInfo savingFor,savingSince,trainDue;
    static void FinanceFields(Type state){
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        var goal=state?.GetField("SavingFor",flags);
        var clock=state?.GetField("SavingSince",flags);
        var next=state?.GetField("NextTrain",flags);
        if(goal?.FieldType!=typeof(string)||clock?.FieldType!=typeof(float)||next?.FieldType!=typeof(float)||
           goal.IsInitOnly||clock.IsInitOnly){
            savingFor=savingSince=trainDue=null;
            return;
        }
        savingFor=goal;savingSince=clock;trainDue=next;
    }
    static void Reassess(RidgeBattle run,Battle b,int who,object state,float now){
        // A saving intention is local to the bundled computer's planner.
        // No native queue, construction, technology or balance is written.
        if(savingFor==null||!savingFor.DeclaringType.IsInstanceOfType(state)||!float.IsFinite(now)||now<0||
           savingFor.GetValue(state) is not string id||!Colleges.Research.TryGetValue(id,out var course)||!course.Tier)return;
        if(run.ClosedCourse(b,id,(Slot)who)){
            savingFor.SetValue(state,null);
            return;
        }
        // Two active tier tracks can otherwise reset the same 120 s training
        // pause on every research pass. Respect the full pause after each
        // real production pass, even if the target of the savings changes.
        float next=(float)trainDue.GetValue(state);
        float since=(float)savingSince.GetValue(state);
        if(next>=0&&since>=0&&since<=now&&now-next>=120f&&now-since<120f)
            savingSince.SetValue(state,now-120f);
    }
    static bool triedHelper;
    static readonly Harmony ai=new("aia.northvandea.assault");
    internal static void Campaign(){
        if(triedHelper)return;
        triedHelper=true;
        try{
            var helper=AccessTools.TypeByName("DoW4UAPort.PackAI");
            if(helper==null||helper.Assembly.GetName().Name!="DoW4UAPort"||
               helper.Module.ModuleVersionId!=NorthernArmy.Module)return;
            var state=helper.GetNestedType("SlotState",BindingFlags.Public|BindingFlags.NonPublic);
            if(state==null)return;
            const BindingFlags fields=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
            controllingSlot=state.GetField("Slot",fields);
            waveDue=state.GetField("NextWave",fields);
            var drive=AccessTools.DeclaredMethod(helper,"Drive",new[]{typeof(Battle),state,typeof(float)});
            var train=AccessTools.DeclaredMethod(helper,"Produce",new[]{typeof(Battle),typeof(KingArt.GameLib.Game),
                     typeof(int),typeof(Slot),typeof(ProductionOptionId)});
            if(controllingSlot?.FieldType!=typeof(int)||waveDue?.FieldType!=typeof(float)||waveDue.IsInitOnly||
               drive==null||train==null||!drive.IsStatic||!train.IsStatic||
               drive.ReturnType!=typeof(void)||train.ReturnType!=typeof(void))return;
            FinanceFields(state);
            retinue=ResolveRetinue(helper);
            var construct=AccessTools.DeclaredMethod(helper,"Construct",new[]{typeof(Battle),typeof(KingArt.GameLib.Game),
                typeof(Slot),typeof(KingArt.BattleLib.Construction.ConstructionOptionId),typeof(UnityEngine.Vector3)});
            bool prepared=construct!=null&&construct.IsStatic&&construct.ReturnType==typeof(void)&&YardFields(state);
            ai.Patch(drive,prefix:new HarmonyMethod(typeof(FieldService),nameof(Lead)),
                postfix:prepared?new HarmonyMethod(typeof(FieldService),nameof(SiteReceipt)):null);
            if(prepared)ai.Patch(construct,prefix:new HarmonyMethod(typeof(FieldService),nameof(Arms)));
            ai.Patch(train,prefix:new HarmonyMethod(typeof(FieldService),nameof(Fund)));
            var research=AccessTools.DeclaredMethod(helper,"Research",new[]{typeof(Battle),typeof(KingArt.GameLib.Game),
                typeof(int),typeof(Slot),typeof(KingArt.BattleLib.Research.ResearchOptionId)});
            if(research!=null&&research.IsStatic&&research.ReturnType==typeof(void))
                ai.Patch(research,prefix:new HarmonyMethod(typeof(FieldService),nameof(Council)));
            Log.L.LogInfo("North Vandea • Chaos objective orders and heavy production ready");
        }catch(Exception e){
            try{ai.UnpatchSelf();}catch(Exception fail){Log.L.LogWarning("North Vandea orders detach "+fail.Message);}
            Log.L.LogWarning("North Vandea leaves helper orders unchanged • "+e.Message);
        }
    }
    static void Lead(Battle __0,object __1,float __2){
        var run=Current;
        if(run==null||!run.Matches(__0)||__1==null||!float.IsFinite(__2))return;
        try{
            int who=(int)controllingSlot.GetValue(__1);
            if(!run.Poll(__0,who,__2)||!run.Bot(__0,who))return;
            // Keep income and every order on the original managed helper.
            // Replace its nearest-other-HQ move for this local scenario only.
            if((float)waveDue.GetValue(__1)<=__2+.5f)waveDue.SetValue(__1,__2+2f);
            run.Polled(who,__2);
            Reassess(run,__0,who,__1,__2);
            run.Direct(__0,who);
        }catch(Exception e){run.Warn("AI orders",e);}
    }
    static bool Fund(Battle __0,int __2,Slot __3,ref ProductionOptionId __4){
        var run=Current;
        if(run==null||!run.Matches(__0))return true;
        try{
            if(!run.Bot(__0,(int)__3))return true;
            if(!run.Prefer(__0,__2,__3,ref __4))return false;
            if(!run.Earmark(__0,__2,__3,__4))return false;
            run.Muster(__0,__2,__3,ref __4,retinue);
            return true;
        }catch(Exception e){run.Warn("AI production",e);return true;}
    }
}

internal sealed partial class RidgeBattle {
    readonly Detachment[] wings=new Detachment[5];
    readonly WarChest[] purse=new WarChest[5];
    readonly Ids troops=new(),lookup=new();
    readonly float[] lastVisit={-1,-1,-1,-1,-1};
    internal bool Poll(Battle b,int who,float clock)=>who>=1&&who<=4&&Matches(b)&&
        (clock<lastVisit[who]||clock-lastVisit[who]>=.25f);
    internal void Polled(int who,float clock)=>lastVisit[who]=clock;
    internal bool Bot(Battle b,int who){
        if(who<1||who>4||!Matches(b)||b._isMultiplayerGame||!Dw4Casemates.Match(b))return false;
        var party=b._battleParticipantSystem;
        var slot=(Slot)who;
        if(party==null||party.LocalBattleSlotId==slot||!party.DoesBattleSlotHaveValidOperator(slot)||
           !party.HasAIOperator(slot)||party.IsBattleSlotRemoved(slot)||(int)party.GetFaction(slot)!=6)return false;
        Slot firstInvader=(Slot)0;
        for(int i=1;i<=4;i++){
            var other=(Slot)i;
            if(party.IsBattleSlotRemoved(other)||!party.DoesBattleSlotHaveValidOperator(other))continue;
            if(i!=1){
                if((int)firstInvader==0)firstInvader=other;
                else if(!party.IsAlly(firstInvader,other)||party.IsEnemy(firstInvader,other))return false;
            }
            if(other==slot)continue;
            bool hostile=who==1||i==1;
            if(party.IsEnemy(slot,other)!=hostile||party.IsAlly(slot,other)==hostile)return false;
        }
        return true;
    }
    Front Situation(Battle b,int who,out Posts survey){
        survey=default;
        var ps=b._battleParticipantSystem;
        int friendly=Friends(b,who),foes=0,found=0;
        for(int i=1;i<=4;i++){
            Slot peer=(Slot)i;
            if(i!=who&&ps.DoesBattleSlotHaveValidOperator(peer)&&!ps.IsBattleSlotRemoved(peer)&&
               ps.IsEnemy((Slot)who,peer))foes|=1<<(i-1);
        }
        var view=View;
        if(view==null)return default;
        survey=ReadPosts(b,checkPost,checkIds);
        for(int i=1;i<=3;i++)if(survey.At(i).Entity>0)found|=1<<(i-1);
        bool clear=view.Status==Shutters.Clear,ready=view.Status==Shutters.Ready;
        return new(who,friendly,foes,survey.With(friendly),found,clear||ready&&view.Leaves.West.Passable,
                   clear||ready&&view.Leaves.South.Passable);
    }
    static bool Life(Battle b,int id,Slot owner,out KingArt.BattleLib.Entities.Unit actor){
        actor=null;
        if(id<=0||!b._unitSystem.TryGetUnit(id,out KingArt.BattleLib.Entities.Unit u)||u==null||u.Pointer==IntPtr.Zero||
           u.EntityId!=id||u.BattleSlotId!=owner||u.MemberCount<=0||
           !b._combatSystem.TryGetDamageModelId(id,out var dm)||
           b._combatSystem.IsDead(dm,UnitAttachmentTargeting.Both))return false;
        actor=u;return true;
    }
    static bool ReadMember(Battle b,Slot slot,int id,Detachment wing,out FileMember row){
        row=default;
        var control=b._behaviourSystem;
        if(!Life(b,id,slot,out var u)||!NorthernArmy.Fighters.Contains(u.Identifier)||
           Battle.ConstructorSystem==null||Battle.ConstructorSystem.IsConstructor(id)||
           !control.TryGetBehaviour(id,out var model)||model==null||model.IsUncontrollable||Committed(b,id)||
           model.CurrentState is not (UnitStateType.Idle or UnitStateType.Moving)||!control.CanGetNewOrder(id))return false;
        if(!control.TryGetActiveOrder(id,out var order)){
            if(model.CurrentState!=UnitStateType.Idle)return false;
            order=UnitOrderType.Stationary;
        }
        bool idle=order is UnitOrderType.Stationary or UnitOrderType.DoNothing or UnitOrderType.Defensive or UnitOrderType.Aggressive;
        bool ours=order==UnitOrderType.AttackMove&&wing.Sent.TryGetValue(id,out var sent)&&u.Pointer==sent.Life&&
            control.TryGetMoveTarget(id,out var target)&&sent.Target.Distance2(new(target.X,target.Y))<24*24;
        if(!idle&&!ours)return false;
        var where=u.Position;
        GroundMark pos=new(where.X,where.Y);
        if(!pos.Good)return false;
        row=new(id,u.Pointer,pos,!u.HasVehicleMember()&&(int)u.FlyingType==0,idle,ours,u.Identifier);
        return true;
    }
    internal void Direct(Battle b,int who){
        if(!Bot(b,who)||b._behaviourSystem==null||b._combatSystem==null||b._unitSystem==null)return;
        var wing=wings[who]??=new();
        int time=b.CurrentTick;
        // Reroute on an actual change of passage permission, not on each shutter animation tick.
        var picture=View;
        bool open=picture!=null&&(picture.Status==Shutters.Clear||
            picture.Status==Shutters.Ready&&(picture.Leaves.West.Passable||picture.Leaves.South.Passable));
        if(time<wing.Due&&open==wing.Open)return;
        wing.Open=open;
        wing.Due=time+hz*5;
        var state=Situation(b,who,out var posts);
        if(!state.Good)return;
        wing.Scans++;wing.Clean(time,hz);
        var slot=(Slot)who;
        troops.Clear();wing.People.Clear();
        b._unitSystem.GetBattleSlotUnitsEntityIds(slot,troops);
        for(int j=0;j<troops.Count&&j<512;j++)
            if(ReadMember(b,slot,troops[j],wing,out var member))wing.People.Add(member);
        if(shutters==Shutters.Ready)detail.Plan(state,watch,wing.People,time,hz);
        if(wing.People.Count==0)return;
        wing.People.Sort(Detachment.Captain);
        int n=0,moved=0,assault=0;
        foreach(var soldier in wing.People){
            if(soldier.Ours)wing.Observe(soldier,time);
            if(AtPost(b,who,soldier,wing,state,posts))continue;
            bool entered=who!=1&&Shoulder.Inside(soldier.Feet);
            bool assigned=shutters==Shutters.Ready&&detail.Target(state,soldier,out _,out _);
            bool scout=!assigned&&soldier.Line&&!entered&&n<2&&(who==1||b._conquerSystem==null||
                b._conquerSystem.CanConquer(soldier.Entity));
            Aim aim=scout?state.Scout(n++):Aim.Hold;
            if(aim==Aim.Hold)aim=state.Main(who==1?assault++:Shoulder.Section(soldier.Entity),!soldier.Line);
            if(aim==Aim.Hold&&!entered&&!assigned)continue;
            var point=state.Position(aim);
            float stop=Arrival(b,soldier,aim,posts);
            Shoulder.Select(state,soldier,ref aim,ref point,ref stop);
            if(aim==Aim.Vault&&entered)stop=Arrival(b,soldier,aim,posts);
            if(assigned)detail.Direct(state,soldier,ref aim,ref point,ref stop);
            if(Gunning(GateId.West,new(who,soldier.Entity,soldier.Life,true))||
               Gunning(GateId.South,new(who,soldier.Entity,soldier.Life,true)))continue;
            if(!wing.Eligible(soldier,point,time,hz,stop))continue;
            // A previous order can synchronously change the game. Check the same
            // life, authority, order and owner immediately before each command.
            if(!Bot(b,who))return;
            if(!ReadMember(b,slot,soldier.Entity,wing,out var still)||still.Life!=soldier.Life||
               still.Key!=soldier.Key||!wing.Eligible(still,point,time,hz,stop))continue;
            var to=new Vector2D{X=point.X,Y=point.Z};
            bool accepted=b._behaviourSystem.OrderAttackMoveTo(still.Entity,to).DidAcceptOrder;
            wing.Remember(still,time,hz,aim,point,accepted);
            if(accepted&&++moved==16){
                // Do not flood the native command queue on a change of permission.
                // Continue a long column on a later planner pass.
                wing.Due=time+hz;
                break;
            }
        }
        if(moved>0&&wing.Reports++<12)
            Log.L.LogInfo($"North Vandea • AI {who} sent {moved} / {wing.People.Count} toward sites and open lanes • owned {state.Owned} open {state.West}/{state.South}");
    }
}
