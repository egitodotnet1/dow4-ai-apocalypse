using System;
using KingArt.BattleLib;
using Princeps.Field;
using UnityEngine;
using Men=Il2CppSystem.Collections.Generic.List<int>;

namespace Princeps.Ground;

internal sealed partial class Control
{
    readonly Column column=new();
    readonly Men company=new();
    float checkCompany,companyNote;
    bool showCompany=true,guideFailed;
    internal string Marching {get;private set;}
    System.Numerics.Vector3 escortGoal;
    bool pointingToHost;
    internal float Bearing(Runner player)
    {
        if(!pointingToHost)return column.Bearing(player.Foot,player.Heading);
        var v=escortGoal-player.Foot;
        return MathF.IEEERemainder(MathF.Atan2(v.X,v.Z)/Runner.Rad-player.Heading,360);
    }

    internal void FollowArmy(Runner player,bool change)
    {
        if(change && !guideFailed)
        {
            showCompany=!showCompany;
            Tell(showCompany?"Squad marker on":"Squad marker off",1.5f);
            checkCompany=0;
        }
        if(!showCompany || guideFailed || !Commanded || Mounted || !Bound)
        {
            Marching=null;
            return;
        }
        float now=Time.unscaledTime;
        if(now<checkCompany && column.Unit!=reserved)return;
        checkCompany=now+.32f;
        try
        {
            pointingToHost=HostAlive() && Local(HostId,out _);
            if(pointingToHost && Local(HostId,out var host))
            {
                escortGoal=WorldPos(host.Position).N();
                int distance=(int)MathF.Round(System.Numerics.Vector3.Distance(player.Foot,escortGoal));
                Marching=HostName+"    "+distance+" m";
                return;
            }
            company.Clear();
            battle._unitSystem.GetBattleSlotUnitsEntityIds(slot,company);
            column.Start(now,player.Foot);
            for(int i=0;i<company.Count;i++)
            {
                int id=company[i];
                if(id==reserved || id==Id || !Local(id,out var other) || other.HasVehicleMember())continue;
                var point=Vectrics.Vector2DUtil.ToVector3(other.Position,player.Foot.Y);
                column.Read(id,other.Pointer.ToInt64(),point.N(),Battle.OrderSystem.HasActiveOrder(id));
            }
            Marching=null;
            if(!column.Finish() || !Local(column.Unit,out var leader))return;
            var name=Title(leader.Identifier);
            if(name.Length>18)name=leader.Identifier.Contains("intercessor")?"INTERCESSORS":"INFANTRY";
            Marching=name+"    "+column.Metres+" m";
            if(Record.Inspect && now>=companyNote)
            {
                companyNote=now+2;
                Record.Event("march",$"focus={Id} other={column.Unit} range={column.Metres} bearing={Bearing(player):0} label={name}");
            }
        }
        catch(Exception e)
        {
            Record.Fault("friendly marker",e);
            guideFailed=true;
            Marching=null;
        }
    }
}
