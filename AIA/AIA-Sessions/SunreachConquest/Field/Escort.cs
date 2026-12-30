using System;
using KingArt.BattleLib;
using Princeps.Sunreach;
using Princeps.Transit;
using V=System.Numerics.Vector3;

namespace Princeps.Ground;

internal sealed partial class Control
{
    const string Cadian="unit_imp_guardsman_shocktroop-lasgun";

    internal bool EligibleDetail(V at,out int unit,out int count)
    {
        unit=selection.MainSelection;
        count=0;
        if(!Selected(unit)||!Local(unit,out var u)||u.Identifier!=Cadian||
            u.MemberCount<1||u.MemberCount>Detachment.Capacity||
            Across(at,WorldPos(u.Position).N())>240||!Selectable(unit))return false;
        // A new boarding order currently supports intact basic lasgun sections.
        // Leave attached leaders and unfamiliar health profiles in the RTS.
        var system=Battle.CombatSystem;
        if(!system.TryGetDamageModel(u.DamageModelId,out var hp)||hp==null||!hp.Enabled||
            !float.IsFinite(hp.CurrentHealth))return false;
        float total=0;
        for(int i=0;i<u.MemberCount;i++)
        {
            int n=u.GetMemberEntityId(i);
            if(n<=0||!system.TryGetDamageModelMemberId(n,out var id)||system.IsMemberDead(id)||
               system.IsMemberAttached(id)||!system.GetDamageModelIdForMemberId(id).Equals(u.DamageModelId))
                return false;
            float health=system.GetFullMemberHealth(id);
            if(!float.IsFinite(health)||health<=0)return false;
            total+=health;
        }
        if(Math.Abs(hp.CurrentHealth-total)>.1f)return false;
        count=u.MemberCount;
        return true;
    }

    internal bool Regrouped(Detachment group)=>AtHome(group,out _);

    internal bool DetailGone(Detachment g)
    {
        if(g==null||!g.Unloading||battle.Pointer!=Battle.Instance?.Pointer||
           !game.IsBattleRunning||game.IsMultiplayerGame||game.LocalPlayerBattleSlotId!=slot||
           Battle.ReserveSystem.IsUnitInReserve(g.Entity))return false;
        if(!battle._unitSystem.TryGetUnit(g.Entity,out KingArt.BattleLib.Entities.Unit u)||u==null)return true;
        return u.Pointer.ToInt64()==g.Instance&&u.BattleSlotId==slot&&u.Identifier==g.Label&&
            (u.IsMarkedForDelayedDeath||u.MemberCount==0);
    }

    internal void StopDetail(Detachment g)
    {
        if(Commanded&&Mine()&&g!=null&&reserved==g.Entity&&reservedIdentity==g.Instance)
            ReservePlayer(-1,0);
    }
}

internal enum EscortStep { Idle, Approach, Ticket, Transfer, Aboard, Deck, Queued, Home, Release, Confirm, Returned, Failed }

internal sealed partial class Session
{
    Escort wing;
    bool AtAirfield=>order==WestApron&&trip!=null&&!trip.Gliding&&!trip.Inside&&!trip.Riding&&
        !rider.OnDeck&&V.DistanceSquared(trip.Feet,Lift.Home.Feet)<28*28;

    void StartEscort()
    {
        if(!AtAirfield||wing!=null||!Playing||!control.Commanded)return;
        var apron=Helipad.Out(Lift.Home,new V(0,0,Cabin.Toe-8.9f));
        var shuttle=Campaign.West;
        if(!control.EligibleDetail(apron,out int owner,out int count)||!shuttle.HoldFor(owner,count))return;
        bool taken=false;
        try
        {
            var g=control.Rendezvous(apron,V.UnitX);
            if(g==null||g.Entity!=owner||g.Members.Length!=count)
            {
                control.StopDetail(g);
                return;
            }
            wing=new Escort(this,g);
            rampOwner=g;
            taken=true;
        }
        finally
        {
            if(!taken)shuttle.Release(owner);
        }
    }

    void FlyEscort()
    {
        if(wing==null)return;
        wing.Update();
        if(!wing.Complete)return;
        wing.Dispose();
        wing=null;
    }

    sealed class Escort:IDisposable
    {
        readonly Session s;
        readonly Control book;
        readonly Airlift lift;
        readonly int baseCount;
        internal readonly Detachment Team;
        internal EscortStep Step {get;private set;}
        internal bool Complete=>Step==EscortStep.Returned||Step==EscortStep.Idle;
        internal float Changed {get;private set;}
        internal bool CanRecall=>Step==EscortStep.Deck&&Present>0&&!lift.Ship.Manual&&
            s.Campaign.Match.Result==Outcome.Open;
        internal int Lost {get;private set;}
        internal int Present=>Team.Members.Length-System.Numerics.BitOperations.PopCount((uint)Lost);
        internal int Checks {get;private set;}
        internal int ReturnedLosses {get;private set;}
        readonly FieldCare care;
        internal float ReturnedInjury {get;private set;}
        internal int Wounded=>care.Read(Team.Members).Wounded;
        bool treated;
        long treatedTick;
        internal float PeakReturn {get;private set;}=float.PositiveInfinity;
        float locked,verify,refresh;
        RampFile plan;
        int pending;
        bool passedToArmy;
        int[] touchdown;
        bool disposed;
        float Now=>s.Campaign.Infantry.Time;

        internal Escort(Session session,Detachment team)
        {
            s=session;
            Team=team;
            care=new FieldCare(team.Members);
            book=new Control(s.game,s.folder);
            lift=s.Campaign.West;
            baseCount=lift.Delivered;
            locked=Now;
            State(EscortStep.Approach);
        }

        void State(EscortStep next,string why="")
        {
            Changed=Now;
            Step=next;
            Record.Event("escort",$"time={Changed:f2} step={next} entity={Team.Entity} members={Team.Members.Length} losses={Lost} ramp={lift.Count} {why}");
        }

        internal void Cancel()
        {
            if(Step!=EscortStep.Approach||Team.Cargo)return;
            s.control?.StopDetail(Team);
            if(s.rampOwner==Team)s.rampOwner=null;
            lift.Release(Team.Entity);
            State(EscortStep.Idle);
        }

        void Approach()
        {
            var c=s.control;
            if(!s.Playing||s.trip==null||s.trip.Dead||!lift.Held||!lift.WillBoard||!c.Commanded||
               !c.Roll(Team,Now)||!Team.FullHealth||Now-Changed>70)
            {
                Cancel();
                return;
            }
            if(!Team.Verified){locked=Now;return;}
            // A selected formation waits on its own feet until the player actually embarks.
            if(Now-locked<1.05f||!s.trip.Inside||s.trip.InTail||Now<refresh)return;
            refresh=Now+.14f;
            if(!c.Roll(Team,Now,true)||!Team.Verified||!Team.FullHealth)return;
            plan=RampFile.Try(lift,Team.Entity,Team.Members,Team.Positions);
            if(plan==null)return;
            if(!c.Stow(Team,Now)){Cancel();return;}
            s.rampOwner=null;
            State(EscortStep.Ticket);
        }

        bool Owns()
        {
            if(Now<verify)return true;
            verify=Now+.2f;
            if(book.Custody(Team,out var ticket)&&!ticket.DeploymentTriggered&&!book.Local(Team.Entity,out _))
            {
                Checks++;
                return true;
            }
            return false;
        }

        void Ticket()
        {
            if(!Owns())
            {
                verify=0;
                if(Now-Changed>2)State(EscortStep.Failed,"missing reserve receipt");
                return;
            }
            if(!lift.TakeFormation(plan))
            {
                // No soldier left the apron. Undo this ticket as soon as DW4 permits.
                State(EscortStep.Release,"ramp closed");
                return;
            }
            plan=null;
            State(EscortStep.Transfer);
        }

        internal void DeckInjury(Marine m)
        {
            if(m.Native<=0||m.Side!=1||m.Player||Complete||Step==EscortStep.Failed)return;
            care.Take(m.Native,m.Health,m.Full);
            if(m.Alive)return;
            int j=Array.IndexOf(Team.Members,m.Native);
            if(j<0||(Lost&1<<j)!=0)return;
            Lost|=1<<j;
            Record.Event("fallen",$"entity={Team.Entity} member={m.Native} remaining={Present} time={Now:f2}");
        }

        internal int[] Survivors()
        {
            if(Lost==0)return Team.Members;
            int i=0;
            var ids=new int[Present];
            for(int j=0;j<Team.Members.Length;j++)
                if((Lost&1<<j)==0)ids[i++]=Team.Members[j];
            return ids;
        }

        internal void Recall()
        {
            if(!CanRecall)return;
            if(lift.CanCollect)Collect();
            else State(EscortStep.Queued,"wait for prior flight");
        }

        void Collect()
        {
            // Only reserve berths when this craft has delivered everyone
            // from its last flight. The casualty mask can change in the queue.
            if(Present==0){State(EscortStep.Release,"no survivors");return;}
            if(!lift.CanCollect)return;
            if(lift.Recall(Survivors()))State(EscortStep.Home);
            else State(EscortStep.Deck,"roster changed");
        }

        void BackAtBase()
        {
            if(lift.Recovering&&lift.Return!=Backhaul.Apron)return;
            if(lift.Return==Backhaul.Apron)
            {
                touchdown??=Survivors();
                if(!lift.AtApron(touchdown))
                {
                    State(EscortStep.Failed,"party changed");
                    return;
                }
            }
            if(!book.Lower(Team,Team.Goal))
            {
                if(Now-Changed>6)State(EscortStep.Failed,"rejected ground point");
                return;
            }
            pending=Lost;
            State(EscortStep.Confirm);
        }

        bool TransferBack()
        {
            if(!book.Regrouped(Team))return false;
            if(touchdown!=null)
            {
                // Use a separate read for the initial handover. Later Roll
                // calls inspect positions after combat losses are applied.
                if(!book.Roll(Team,Now,true))return false;
                float peak=0,sum=0;
                foreach(var row in lift.Seats)if(row.Present)
                {
                    int index=Array.IndexOf(Team.Members,row.Member);
                    if(index<0)throw new InvalidOperationException("Lost return identity");
                    var end=lift.Ship.Out(row.Feet);
                    float d=V.Distance(end,Team.Positions[index]);
                    sum+=d;peak=Math.Max(peak,d);
                    Record.Event("handoff",$"id={row.Member} station={row.Row} from={end} to={Team.Positions[index]} d={d:f3}");
                }
                Record.Event("returnedFeet",$"soldiers={touchdown.Length} mean={sum/touchdown.Length:f3} peak={peak:f3} paths={lift.HomePaths} fallback={lift.Fallbacks}");
                PeakReturn=peak;
                if(!lift.ReleaseParty(touchdown))
                {
                    State(EscortStep.Failed,"release changed");
                    return false;
                }
            }
            lift.Release(Team.Entity);
            book.ReadOrders(Team,"restored");
            return true;
        }

        void Confirm()
        {
            if(Now-Changed>7)
            {
                State(EscortStep.Failed,"return readback");
                return;
            }
            if(Battle.ReserveSystem.IsUnitInReserve(Team.Entity))return;
            if(!passedToArmy&&!(passedToArmy=TransferBack()))return;
            if(pending!=0)
            {
                int k=System.Numerics.BitOperations.TrailingZeroCount((uint)pending);
                if(book.MarkCasualty(Team,Team.Members[k]))pending&=~(1<<k);
                return;
            }
            if(Present==0)
            {
                if(book.DetailGone(Team))State(EscortStep.Returned,"squad lost");
                return;
            }
            if(Lost!=0)
            {
                if(!book.ReadSurvivors(Team,Lost))return;
                ReturnedLosses=Team.Members.Length-Present;
                Control.AcceptSurvivors(Team,Lost);
                Lost=0;
            }
            if(!treated)
            {
                var chart=care.Read(Team.Members);
                if(!book.DressWounds(Team,chart,out float loss))return;
                treated=true;
                ReturnedInjury=loss;
                treatedTick=Battle.Instance.CurrentTick;
            }
            if(ReturnedInjury>0&&Battle.Instance.CurrentTick-treatedTick<2)return;
            if(!book.Roll(Team,Now,true)||!Team.Verified)return;
            book.ReadBoots(Team,"returned");
            State(EscortStep.Returned);
        }

        internal void Update()
        {
            if(Complete||Step==EscortStep.Failed)return;
            if(Step==EscortStep.Approach){Approach();return;}
            if(Step==EscortStep.Ticket){Ticket();return;}
            if(Step==EscortStep.Confirm){Confirm();return;}
            if(!Owns()){State(EscortStep.Failed,"reserve changed");return;}
            switch(Step)
            {
                case EscortStep.Transfer:
                    if(lift.Count==lift.Seated&&lift.Count>0)State(EscortStep.Aboard);
                    break;
                case EscortStep.Aboard:
                    if(lift.Delivered-baseCount>=Team.Members.Length)
                        State(EscortStep.Deck);
                    break;
                case EscortStep.Deck:
                    if(Present==0)State(EscortStep.Release,"all down");
                    break;
                case EscortStep.Queued:
                    Collect();
                    break;
                case EscortStep.Home:
                    if(lift.Return==Backhaul.Apron||Present==0)
                        State(EscortStep.Release);
                    break;
                case EscortStep.Release:
                    BackAtBase();
                    break;
            }
        }

        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            Cancel();
            book.Dispose();
        }
    }
}
