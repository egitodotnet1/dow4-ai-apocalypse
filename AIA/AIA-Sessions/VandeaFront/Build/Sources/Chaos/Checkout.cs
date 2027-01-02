// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Finish pricing privately registered upgrades before the battle sees them.
// Never alter the shared prototype, a mixed-faction entry, or any live wallet.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using KingArt.BattleLib.Resources;
using KingArt.Data;
using Model=KingArt.BattleLib.Data.UpgradeSimulationData;
using Costs=Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<KingArt.BattleLib.Resources.ResourceCost>;

namespace Demeisen.Chaos;

internal static class Checkout {
    const ResourceType R=ResourceType.Requisition,P=ResourceType.Power;
    const string Prefix="upg_w30_6_";
    // The helper reads integer registration data. Native ResourceCost retains the full quarter.
    // Both admission and cancellation use that native cost. No extra wallet transaction.
    internal sealed record Quote(string Unit,int Req,int Power,int Declared,float ExactR,float ExactP){
        // A lower integer requirement cannot veto a payable fraction.
        internal int Gate=>(int)ExactR;
        internal static Quote Read(string id,JsonElement v,JsonElement prices){
            var actual=prices.GetProperty(id);
            if(actual.GetArrayLength()!=2)throw new InvalidDataException(id+" checkout pair");
            var q=new Quote(v.GetProperty("unit").GetString(),v.GetProperty("r").GetInt32(),
                v.GetProperty("p").GetInt32(),v.GetProperty("modkit_r").GetInt32(),
                actual[0].GetSingle(),actual[1].GetSingle());
            if(!PricePair.Valid(q.Req,q.ExactR)||!PricePair.Valid(q.Power,q.ExactP))
                throw new InvalidDataException(id+" checkout values");
            return q;
        }
    }
    static readonly Dictionary<string,Quote> tariffs=new(StringComparer.Ordinal);
    static readonly Dictionary<string,object> bound=new(StringComparer.Ordinal);
    static readonly HashSet<string> points=new(StringComparer.Ordinal){
        Prefix+"listeningpost",Prefix+"listeningpost_upgrade1",Prefix+"listeningpost_upgrade2",
        Prefix+"powergenerator1",Prefix+"powergenerator2",Prefix+"powergenerator3"
    };
    static FieldInfo table,priceR,priceP,deposit,squad;
    internal static void Load(string file){
        using var json=JsonDocument.Parse(File.ReadAllBytes(file));
        var root=json.RootElement;
        var rule=root.GetProperty("chaos_checkout");
        if(root.GetProperty("faction").GetInt32()!=6||rule.GetProperty("version").GetInt32()!=1||
           rule.GetProperty("percent").GetInt32()!=25||!rule.GetProperty("nativeGear").GetBoolean()||
           rule.GetProperty("pointUpgrades").GetInt32()!=points.Count)
            throw new InvalidDataException("Chaos price contract");
        var prices=rule.GetProperty("orders");
        if(prices.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("order table");
        var fresh=new Dictionary<string,Quote>(StringComparer.Ordinal);
        foreach(var item in root.GetProperty("leaders").EnumerateObject()){
            var name=item.Name;var v=item.Value;
            var q=Quote.Read(name,v,prices);
            if(!(name.StartsWith("upg_cha_",StringComparison.Ordinal)||name.StartsWith("upg_dae_",StringComparison.Ordinal))
                ||!name.StartsWith("upg_"+q.Unit.Substring(5)+"_",StringComparison.Ordinal)
                ||q.Declared<20||q.Declared>40||q.Req<1||q.Power<0)
                throw new InvalidDataException("invalid charge "+name);
            fresh.Add(name,q);
        }
        if(fresh.Count!=287)throw new InvalidDataException("upgrade count");
        tariffs.Clear();bound.Clear();
        foreach(var row in fresh)tariffs.Add(row.Key,row.Value);
    }
    static FieldInfo Field(Type t,string key,Type kind){
        var f=AccessTools.Field(t,key);
        return f!=null&&!f.IsStatic&&!f.IsInitOnly&&f.FieldType==kind?f:throw new MissingFieldException(t.FullName,key);
    }
    internal static void Bind(Type host){
        table=AccessTools.Field(host,"ById");
        if(table==null||!table.IsStatic||!typeof(IDictionary).IsAssignableFrom(table.FieldType))
            throw new MissingFieldException(host.FullName,"ById");
        var t=table.FieldType.GenericTypeArguments[1];
        priceR=Field(t,"R",typeof(int));priceP=Field(t,"P",typeof(int));
        deposit=Field(t,"ModR",typeof(int));squad=Field(t,"Unit",typeof(string));
    }
    static MethodInfo Creator(string name){
        var t=AccessTools.TypeByName("DoW4.ModKit.Data."+name);
        var m=t==null?null:AccessTools.Method(t,"Create");
        if(m==null||!m.IsStatic||m.ReturnType!=typeof(UpgradeData))
            throw new MissingMethodException(name,"Create");
        return m;
    }
    internal static void Attach(Harmony h){
        Load(Path.Combine(Plugin.Pack,"aia-research-costs.json"));
        var helper=AccessTools.TypeByName("DoW4UAPort.LeaderGate");
        if(helper==null||!SharedWard.Compatible(helper.Assembly.GetName().Name,helper.Module.ModuleVersionId))
            throw new NotSupportedException("unsupported Chaos leader helper");
        Bind(helper);
        var point=Creator("PointUpgradeRoots");var gear=Creator("SquadWargear");
        h.Patch(point,postfix:new HarmonyMethod(typeof(Checkout),nameof(AtPoint)));
        h.Patch(gear,postfix:new HarmonyMethod(typeof(Checkout),nameof(AtSquad)));
        Plugin.Logbook.LogInfo("Chaos checkout | private squad and point pricing active");
    }

    static bool Same(Costs a,Costs b){
        if(a==null||b==null||a.Length!=b.Length)return false;
        for(int i=0;i<a.Length;i++)
            if(a[i].TypeOfResource!=b[i].TypeOfResource||a[i].Amount!=b[i].Amount)return false;
        return true;
    }
    static void Assign(Model d,Costs target){
        d._upgradeCost=target;
        d._cachedCombinedUpgradeCosts=null;
        if(!Same(d.UpgradeCost,target))throw new InvalidDataException("upgrade cost read-back");
    }
    static Costs Full(Quote q){
        var cost=new Costs(q.ExactP==0?1:2);
        cost[0]=new ResourceCost(R,q.ExactR);
        if(q.ExactP!=0)cost[1]=new ResourceCost(P,q.ExactP);
        return cost;
    }
    static bool Matches(object line,Quote q,int req,int held,int power)=>
        (string)squad.GetValue(line)==q.Unit&&(int)priceR.GetValue(line)==req&&
        (int)deposit.GetValue(line)==held&&(int)priceP.GetValue(line)==power;
    internal static bool Commit(string id,Model d){
        if(!tariffs.TryGetValue(id,out var q)||d==null||d.Identifier!=id||(int)d.Faction!=6)return false;
        var line=((IDictionary)table.GetValue(null))?[id];
        if(line==null)throw new InvalidOperationException(id+" no matching UA leader");
        bool already=bound.TryGetValue(id,out var previous)&&ReferenceEquals(line,previous);
        int oldReq=already?q.Gate:q.Req,oldR=already?q.Gate:q.Declared,oldP=already?0:q.Power;
        if(!Matches(line,q,oldReq,oldR,oldP))throw new InvalidDataException(id+" price mismatch");
        var full=Full(q);
        var before=d.UpgradeCost;
        if(already&&Same(before,full))return true;
        if(before==null||before.Length!=1||before[0].TypeOfResource!=R||before[0].Amount!=q.Declared)
            throw new InvalidDataException(id+" unexpected base cost");
        var raw=d._upgradeCost;var cache=d._cachedCombinedUpgradeCosts;
        try{
            Assign(d,full);
            // UAPort still validates structure, research and row prerequisites.
            // The engine now checks both R and P, so installation owes nothing.
            priceR.SetValue(line,q.Gate);deposit.SetValue(line,q.Gate);priceP.SetValue(line,0);
            if(!Matches(line,q,q.Gate,q.Gate,0)||!Same(d.UpgradeCost,full))
                throw new InvalidDataException(id+" charge verification");
            bound[id]=line;
        }catch{
            try{priceR.SetValue(line,oldReq);deposit.SetValue(line,oldR);priceP.SetValue(line,oldP);}
            finally{d._upgradeCost=raw;d._cachedCombinedUpgradeCosts=cache;}
            if(!Same(d.UpgradeCost,before)||!Matches(line,q,oldReq,oldR,oldP))
                throw new InvalidOperationException(id+" rollback failed");
            throw;
        }
        return true;
    }

    static void AtSquad(UpgradeData __result){
        if(__result==null)return;
        try{
            var id=__result.Identifier;
            if(!Commit(id,__result.SimulationData))return;
            var q=tariffs[id];
            Plugin.Logbook.LogInfo(FormattableString.Invariant($"Chaos checkout | {id} declaration={q.Declared}R order={q.ExactR:0.##}R/{q.ExactP:0.##}P install=0R/0P"));
        }catch(Exception e){Plugin.Warn("pricing squad "+__result.Identifier,e);}
    }
    internal static bool Point(string stock,string id,Model original,Model d,out string report){
        report="";
        if(!points.Contains(id)||stock!="upg_spm_"+id.Substring(Prefix.Length)||
           original==null||d==null||d.Pointer==original.Pointer||d.Pointer==IntPtr.Zero||
           (int)d.Faction!=6||(int)original.Faction==6||
           original.Identifier!=stock||d.Identifier!=id)return false;
        var donor=original.UpgradeCost;
        if(donor==null)throw new InvalidDataException(id+" no stock cost");
        var target=new Costs(donor.Length);
        for(int i=0;i<donor.Length;i++){
            var c=donor[i];
            if(c.TypeOfResource==R||c.TypeOfResource==P){
                if(!float.IsFinite(c.Amount)||c.Amount<0)throw new InvalidDataException(id+" invalid stock price");
                c.Amount*=.25f;
            }
            target[i]=c;
        }
        var before=d.UpgradeCost;
        if(!Same(before,target)){
            if(!Same(before,donor))throw new InvalidDataException(id+" unexpected clone price");
            var raw=d._upgradeCost;var cache=d._cachedCombinedUpgradeCosts;
            try{
                Assign(d,target);
                if(!Same(original.UpgradeCost,donor))throw new InvalidDataException(id+" source changed");
            }catch{
                d._upgradeCost=raw;d._cachedCombinedUpgradeCosts=cache;
                if(!Same(d.UpgradeCost,before))throw new InvalidOperationException(id+" point rollback failed");
                throw;
            }
        }
        report=id+" source="+Terms(donor)+" order="+Terms(target);
        return true;
    }
    static string Terms(Costs items){
        var list=new List<string>();
        for(int i=0;i<items.Length;i++){
            var c=items[i];
            list.Add(FormattableString.Invariant($"{c.Amount:0.####}{c.TypeOfResource}"));
        }
        return list.Count==0?"free":string.Join("/",list);
    }
    static void AtPoint(string __0,string __1,UpgradeData __result){
        if(__result==null||!points.Contains(__1))return;
        try{
            if(!Model.TryGetEntry(__0,out var donor)||
                !Point(__0,__1,donor,__result.SimulationData,out string report))
                throw new InvalidDataException(__1+" registration mismatch");
            Plugin.Logbook.LogInfo("Chaos checkout | "+report);
        }catch(Exception e){Plugin.Warn("pricing point "+__1,e);}
    }
}
