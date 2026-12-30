using System;
using KingArt.BattleLib;
using KingArt.BattleLib.Factions;
using Princeps.Sunreach;
using Ids=Il2CppSystem.Collections.Generic.List<int>;
using static Princeps.Sunreach.Metric;

namespace Princeps.Ground;

// Read the registered, public Sunreach objectives. No ownership, order,
// selection or progress is written back to the native conquer system.
internal sealed partial class Session
{
    Ids points;
    float pollAt;
    int pointMark=-1,transferMark=-1;
    readonly int[] links=new int[Stations.Count];
    readonly int[] claims=new int[Stations.Count];
    readonly bool[] dispute=new bool[Stations.Count];
    int reports;
    bool suppressNative;

    void FieldRoster()
    {
        var land=Campaign.Match.Land;
        land.Occupied=Playing;
        land.Rider=trip;
        if(suppressNative||column.Time<pollAt)return;
        pollAt=column.Time+.48f;
        if(!game.IsBattleRunning||game.IsMultiplayerGame||!Guard())return;
        try
        {
            points??=new Ids();
            points.Clear();
            var conquer=Battle.ConquerSystem;
            var owners=Battle.BattleParticipantSystem;
            var spatial=Battle.SpatialSystem;
            var view=game.BattleView.EntitySystemActor;
            if(conquer==null||owners==null||spatial==null||view==null)return;
            conquer.FillAllConquerableEntityIds(points);
            if(points.Count>2048)throw new InvalidOperationException("Sunreach objectives out of range");
            Array.Fill(links,-1);
            Array.Clear(claims,0,claims.Length);
            Array.Clear(dispute,0,dispute.Length);
            var home=game.LocalPlayerBattleSlotId;
            int measured=0,shown=0;
            for(int n=0;n<points.Count;n++)
            {
                int id=points[n];
                if(id<0||!conquer.IsConquerable(id)||!spatial.TryGetPosition(id,out var at))continue;
                var pos=Vectrics.Vector2DUtil.ToVector3(at,0);
                int i=land.Identify(Number(pos));
                if(i<0)continue;
                measured++;
                if(links[i]!=-1){links[i]=-2;claims[i]=0;dispute[i]=false;continue;}
                links[i]=id;
                bool visible=view.TryGetActor(id,out var body)&&body!=null&&body.Visible&&
                    !body.InFogOfWar&&view.IsVisible(id);
                bool ours=owners.HasBattleSlotId(id,home);
                if(reports<1)Record.Event("nativepost",$"layout={Stations.Id[i]} entity={id} x={pos.x:f2} z={pos.z:f2} visual={visible} ours={ours}");
                if(!ours&&!visible)continue;
                shown++;
                if(ours)claims[i]=1;
                else if(owners.TryGetBattleSlotId(id,out var slot)&&slot>BattleSlotId.Neutral&&
                        owners.IsBattleSlotIdValid(slot)&&owners.IsEnemy(home,slot))claims[i]=-1;
                dispute[i]=visible&&claims[i]!=0&&conquer.IsBeingConquered(id);
            }
            int state=0;
            for(int k=0;k<links.Length;k++)
            {
                land.Source(k,claims[k],dispute[k]);
                state=state*6+(dispute[k]?3:0)+claims[k]+1;
            }
            if(reports<2||state!=pointMark||transferMark!=land.Transfers||reports%32==0)
                Record.Event("groundflags",$"t={land.Crews.Time:f2} native={points.Count} matched={measured} public={shown} claims={string.Join(",",claims)} flags={land.West}:{land.East} changes={land.Transfers} presence={land.Tanks} mutual={land.Both} pilot={land.Standing}");
            pointMark=state;
            transferMark=land.Transfers;
            reports++;
        }
        catch(Exception e)
        {
            for(int k=0;k<Stations.Count;k++)land.Source(k,0,false);
            if(Record.ListRead(e)){Record.Changed("public ground posts",e);return;}
            suppressNative=true;
            Record.Event("frontfault",e.GetType().Name+" "+e.Message);
        }
    }
}
