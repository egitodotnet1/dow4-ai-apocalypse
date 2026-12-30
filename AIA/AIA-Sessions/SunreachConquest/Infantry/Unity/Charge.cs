using System;
using KingArt.BattleLib.Resources;

namespace Princeps.Ground;

internal readonly record struct Charge(float Requisition,float Power,float Capacity)
{
    internal static bool Read(ModifiedResourceCostSet source,int population,out Charge price)
    {
        price=default;
        if(source==null) return false;
        bool req=source.TryGetResourceAmount(ResourceType.Requisition,out var r);
        bool pow=source.TryGetResourceAmount(ResourceType.Power,out var p);
        bool cap=source.TryGetResourceAmount(ResourceType.Population,out var n);
        int count=(req?1:0)+(pow?1:0)+(cap?1:0);
        if(Record.Inspect) Record.Event("cost",$"entries={source.Length} empty={source.IsEmpty} r={req}/{r} p={pow}/{p} n={cap}/{n} listed={population}");
        if(source.IsEmpty || count!=source.Length || !req && !pow) return false;
        if(!req) r=0;
        if(!pow) p=0;
        if(!cap) n=population;
        if(!float.IsFinite(r+p+n) || Math.Min(r,p)<0 || n<0 || r+p<=0 || (cap && n!=population && population>0))
            return false;
        price=new Charge(r,p,n);
        return true;
    }
    internal bool Funds(KingArt.BattleLib.Factions.BattleSlotId slot,out string shortfall)
    {
        shortfall=null;
        var wallet=KingArt.BattleLib.Battle.ResourceSystem;
        if(wallet==null) { shortfall="Check resources in RTS";return false; }
        float available=wallet.GetResource(slot,ResourceType.Requisition);
        float energy=wallet.GetResource(slot,ResourceType.Power);
        if(!float.IsFinite(available+energy)) {shortfall="Check resources in RTS";return false;}
        bool okR=available>=Requisition || wallet.IsResourceIgnored(slot,ResourceType.Requisition);
        bool okP=energy>=Power || wallet.IsResourceIgnored(slot,ResourceType.Power);
        if(!okR || !okP)
        {
            string a=okR?"":$"{Math.Ceiling(Requisition-available)} requisition";
            string b=okP?"":$"{Math.Ceiling(Power-energy)} power";
            shortfall="Need "+a+(!okR && !okP?" and ":"")+b;
        }
        if(Record.Inspect) Record.Event("balance",$"have={available:0.##}/{energy:0.##} want={Requisition:0.##}/{Power:0.##} affordable={okR && okP}");
        return okR && okP;
    }
    public override string ToString()=>$"{Requisition:0.##} requisition   /   {Power:0.##} power"+
         (Capacity>0?$"   /   {Capacity:0.##} pop":"");
}
