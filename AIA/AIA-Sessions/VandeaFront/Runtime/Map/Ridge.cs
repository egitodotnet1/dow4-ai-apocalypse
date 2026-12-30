// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Text.Json;
using NorthVandea;
using Height=KingArt.BattleLib.Spatial.SpatialSystem.LineOfSightHeight;

namespace DoW4AIAMap;
internal static partial class MapWork {
    static FieldIdentity winter;
    static void ReviewField(string id,string sub,JsonElement data,string title,int count){
        if(!FieldIdentity.Matches(id))return;
        winter=FieldIdentity.Read(sub,data,id,title,count);
        Plugin.L.LogInfo($"North Vandea terrain certified {Survey.Geometry} • {winter.Length} movement obstacles");
    }
    static int WinterVisibility(int i){
        if(winter==null)throw new InvalidDataException("Unreviewed winter barriers");
        return (int)(winter.At(i) switch{2=>Height.High,1=>Height.Medium,_=>Height.None});
    }
    static void AdmitWinter(string id,int n){
        if(!FieldIdentity.Matches(id))return;
        if(winter==null||!_ownSlots||Slots!=4||n!=FieldIdentity.Orders||_maxPoints>0||_noNew||_noPlan||_noWalls)
            throw new InvalidDataException("Incomplete winter plan");
        AppDomain.CurrentDomain.SetData("aia.north-vandea.gunfloor",null);
        AppDomain.CurrentDomain.SetData(FieldIdentity.Token,Survey.Geometry);
    }
    static void DisarmWinter(){
        var app=AppDomain.CurrentDomain;
        if(app.GetData(FieldIdentity.Token)!=null)app.SetData(FieldIdentity.Token,null);
        if(app.GetData("aia.north-vandea.gunfloor")!=null)app.SetData("aia.north-vandea.gunfloor",null);
        FieldService.Forget();
    }
}
