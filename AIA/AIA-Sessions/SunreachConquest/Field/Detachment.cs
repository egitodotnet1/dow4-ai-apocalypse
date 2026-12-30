using System;
using KingArt.BattleLib;
using Princeps.Transit;
using V=System.Numerics.Vector3;
using Troop=KingArt.BattleLib.Entities.Unit;
using static System.MathF;

namespace Princeps.Ground;

// A selected formation approaches the apron on the native pathfinder. Keep
// references to one specific company and all its living members across orders.
internal sealed class Detachment
{
    internal const int Capacity=10;
    internal int Entity;
    internal long Instance;
    internal string Label;
    internal int[] Members;
    internal V[] Positions;
    internal V Origin,Goal,Centre;
    internal float Health,LastHealth;
    internal bool FullHealth=>Abs(LastHealth-Health)<.1f;
    internal bool Verified,Cargo,Unloading;
    internal string Mark;
    internal float Gap=999,Furthest=999;
    internal float NextCheck,NextNote,Observed;
    internal int Seen,NextAudit;
}

internal sealed partial class Control
{
    internal static float Across(V a,V b)
    {
        var d=a-b;
        return Sqrt(d.X*d.X+d.Z*d.Z);
    }

    internal int InspectRanks(V at)
    {
        list.Clear();
        battle._unitSystem.GetBattleSlotUnitsEntityIds(slot,list);
        int chosen=-1;
        float best=-1;
        for(int j=0;j<list.Count;j++)
        {
            int id=list[j];
            if(!battle._unitSystem.TryGetUnit(id,out Troop u)||u==null||u.BattleSlotId!=slot||
               !u.IsActive||u.IsMarkedForDelayedDeath)continue;
            int n=u.MemberCount;
            V p=WorldPos(u.Position).N();
            bool allowed=n is >0 and <=Detachment.Capacity&&Selectable(id);
            float distance=Across(at,p);
            Record.Event("rank",$"id={id} name={u.Identifier} count={n} metres={distance:f1} local={allowed} at={p}");
            if(!allowed||distance>240)continue;
            float score=(n>1?400:0)+n*4+240-distance;
            if(score<=best)continue;
            chosen=id; best=score;
        }
        var system=Battle.ReserveSystem;
        Record.Event("convoy",$"candidate={chosen} reserve={system!=null&&system.HasReserve(slot,out _)}");
        return chosen;
    }

    internal Detachment Rendezvous(V toe,V facing)
    {
        if(!Commanded||Bound||Pending||!Mine()||reserved>=0)return null;
        int id=selection.MainSelection;
        if(!Selected(id)||!Local(id,out var u)||u.MemberCount>Detachment.Capacity||!Selectable(id))return null;
        var start=WorldPos(u.Position).N();
        if(Across(start,toe)>240||!Battle.CombatSystem.TryGetDamageModel(u.DamageModelId,out var hp)||hp==null)return null;
        var group=new Detachment{Entity=id,Instance=u.Pointer.ToInt64(),Label=u.Identifier,
            Members=new int[u.MemberCount],Positions=new V[u.MemberCount],Origin=start,Goal=toe,Health=hp.CurrentHealth};
        for(int n=0;n<group.Members.Length;n++)
        {
            int member=u.GetMemberEntityId(n);
            if(member<0||Array.IndexOf(group.Members,member,0,n)>=0)return null;
            group.Members[n]=member;
        }
        ReservePlayer(id,group.Instance);
        if(!Selected(id)){ReservePlayer(-1,0);return null;}
        game.Move(Plane(toe.U()),Plane(facing.U()),-1,false);
        Record.Event("muster",$"id={id} kind={group.Label} members={string.Join(",",group.Members)} hp={group.Health:f1} from={start} to={toe}");
        return group;
    }

    internal void ReadBoots(Detachment g,string stage)
    {
        var ship=string.Join(",",g.Members);
        string group=string.Join(" ",Array.ConvertAll(g.Positions,p=>$"({p.X:f2},{p.Y:f2},{p.Z:f2})"));
        Record.Event("roster",$"{stage} entity={g.Entity} ids={ship} hp={g.LastHealth:f1} at={group}");
    }

    internal bool Roll(Detachment g,float now,bool force=false)
    {
        if(now<g.NextCheck&&!force)return true;
        g.NextCheck=now+.12f;
        if(!Local(g.Entity,out var u)||g.Instance!=u.Pointer.ToInt64()||g.Label!=u.Identifier||
           g.Members.Length!=u.MemberCount)return false;
        if(!Battle.CombatSystem.TryGetDamageModel(u.DamageModelId,out var model)||model==null)return false;
        g.LastHealth=model.CurrentHealth;
        float far=0;
        int seen=0;
        for(int i=0;i<g.Members.Length;i++)
        {
            int soldier=u.GetMemberEntityId(i);
            int index=Array.IndexOf(g.Members,soldier);
            if(soldier<0||index<0||(seen&(1<<index))!=0||
               !battle._unitSystem.TryGetMemberPosition(g.Entity,i,out var place))return false;
            var p=WorldPos(place).N();
            if(!float.IsFinite(p.X+p.Y+p.Z))return false;
            seen|=1<<index;
            g.Positions[index]=p;
            far=Max(far,Across(g.Goal,p));
        }
        var point=WorldPos(u.Position).N();
        g.Centre=point;
        g.Furthest=far;
        g.Gap=Across(point,g.Goal);
        g.Observed=UnityEngine.Time.unscaledTime;
        g.Seen++;
        if(g.Unloading&&now>=g.NextNote)ReadBoots(g,"after");
        bool ready=g.Gap<4.25f&&far<8.6f;
        if(now>=g.NextNote||g.Verified!=ready)
        {
            Record.Event("rally",$"id={g.Entity} gap={g.Gap:f2} last={far:f2} at={point} close={ready} move={Battle.OrderSystem.HasActiveOrder(g.Entity)} held={g.Entity==reserved}");
            g.NextNote=now+2;
        }
        g.Verified=ready;
        return true;
    }
}
