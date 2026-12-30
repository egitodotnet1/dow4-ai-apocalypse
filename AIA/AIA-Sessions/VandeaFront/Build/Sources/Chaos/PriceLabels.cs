// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Text.Json;
using HarmonyLib;
using KingArt.BattleLib.Resources;
using Model=KingArt.UI.DataBindingItems.InGameHud.Resources.ResourceCostViewModel;
using Game=KingArt.GameLib.Game;
namespace Demeisen.Chaos;

// Restrict the display adjustment to a live, single-player Chaos skirmish.
internal static class PriceLabels {
    static PriceDecimals amounts;
    internal static void Bind(JsonElement rule){
        var pairs=rule.GetProperty("fractionalQuotes");
        var fresh=new PriceDecimals();
        foreach(var p in pairs.EnumerateArray()){
            var kind=p[0].GetString();
            if(kind!="R"&&kind!="P")throw new FormatException("Unknown price type");
            fresh.Add(kind=="P",p[1].GetSingle());
        }
        if(fresh.Count==0||fresh.Count!=pairs.GetArrayLength())throw new FormatException("Invalid fractional quotes");
        amounts=fresh;
    }

    internal static void Attach(Harmony h){
        using var json=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Plugin.Pack,"aia-research-costs.json")));
        var source=json.RootElement;
        if(source.GetProperty("faction").GetInt32()!=6)return;
        Bind(source.GetProperty("chaos_checkout"));
        var method=AccessTools.Method(typeof(Model),"Update",new[]{typeof(Game)});
        if(method==null||method.ReturnType!=typeof(void))throw new MissingMethodException("HUD price update");
        h.Patch(method,postfix:new HarmonyMethod(typeof(PriceLabels),nameof(Refresh)));
    }

    // The first faction-specific building can take a minute to finish.
    // Prices are already shown at tick zero. Read the local player's actual
    // skirmish slot instead of waiting for the result portrait's branch.
    static bool Local(Game game){
        if(game==null||game.IsMultiplayerGame||!game.IsBattleRunning||
           game.State!=KingArt.GameLib.GameState.LocalPlaying)return false;
        var b=KingArt.BattleLib.Battle.Instance;
        if(b==null||b._isMultiplayerGame||
            (b.ScenarioModes&KingArt.BattleLib.Config.ScenarioModes.Skirmish)==0)return false;
        var slots=b.BattleSetup?.Slots;
        if(slots==null)return false;
        int me=(int)game.LocalPlayerBattleSlotId;
        if(me<=0)return false;
        bool found=false;
        for(int j=0;j<slots.Count;j++){
            var entry=slots[j];
            if(entry==null||(int)entry.BattleSlotId!=me)continue;
            if(found||(int)entry.ChosenFaction!=6)return false;
            found=true;
        }
        return found;
    }

    static void Refresh(Model __instance,Game __0){
        try{
            if(__instance==null||amounts==null)return;
            var c=__instance._cost;
            var a=c.Amount;
            if(c.TypeOfResource is not (ResourceType.Requisition or ResourceType.Power)||
               a==MathF.Floor(a)||c.TypeOfResource!=__instance.TypeOfResource||!Local(__0))return;
            string exact=amounts.Display(c.TypeOfResource==ResourceType.Power,a,__instance._amount,__instance.Amount);
            if(exact!=null)__instance.Amount=exact;
        }catch(Exception error){Plugin.Warn("fractional price",error);}
    }
}
