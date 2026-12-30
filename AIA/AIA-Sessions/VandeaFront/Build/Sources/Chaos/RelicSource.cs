// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using KingArt.BattleLib;
using KingArt.BattleLib.Config;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
namespace Demeisen.Chaos;

// The ordinary UAPort helper has exactly three clock reads in Relic. Its
// stock, caps, prices, 3 s short-order grace, timeout, arrival accounting
// and 5 s ceiling remain its own. Never redirect Unity's global clock.
internal static class RelicSource {
    static readonly RelicTimeline timeline=new();
    static volatile bool armed;
    internal static void Attach(Harmony harmony){
        var host=AccessTools.TypeByName("DoW4UAPort.Relic");
        if(host==null||!SharedWard.Compatible(host.Assembly.GetName().Name,host.Module.ModuleVersionId))return;
        var begin=AccessTools.DeclaredMethod(host,"Fresh",new[]{typeof(Battle)});
        var poll=AccessTools.DeclaredMethod(host,"Tick",Type.EmptyTypes);
        var commit=AccessTools.DeclaredMethod(host,"Commit",new[]{typeof(Battle),typeof(Slot),typeof(string)});
        var targets=new[]{begin,poll,commit};
        if(targets.Any(m=>m==null||!m.IsStatic||m.ReturnType!=typeof(void))||
           poll.GetMethodBody()?.LocalVariables.ElementAtOrDefault(1)?.LocalType!=typeof(Battle))
            throw new MissingMethodException("relic clock contract");
        // While installing, every already-patched site still returns its
        // original value. A failed patch leaves all three on the old clock.
        foreach(var target in targets)
            harmony.Patch(target,transpiler:new HarmonyMethod(typeof(RelicSource),nameof(Rewrite)));
        armed=true;
        Plugin.Logbook.LogInfo("Chaos | relic time adapter ready, three sites");
    }
    internal static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod){
        var code=instructions.Select(x=>new CodeInstruction(x)).ToList();
        var matches=code.FindAll(x=>x.opcode==OpCodes.Call&&x.operand is MethodInfo m&&
            m.Name=="get_time"&&m.DeclaringType==typeof(UnityEngine.Time)&&m.IsStatic&&
            m.ReturnType==typeof(float)&&m.GetParameters().Length==0);
        if(matches.Count!=1)throw new InvalidDataException("relic clock site count "+matches.Count);
        var method=__originalMethod.Name;
        string next=method switch{
            "Fresh"=>nameof(Begin),"Tick"=>nameof(Poll),"Commit"=>nameof(Book),
            _=>throw new InvalidDataException("unrecognized relic clock reader")};
        int at=code.IndexOf(matches[0])+1;
        var target=AccessTools.DeclaredMethod(typeof(RelicSource),next,new[]{typeof(float),typeof(Battle)});
        if(target==null)throw new MissingMethodException(next);
        code.Insert(at,new CodeInstruction(method=="Tick"?OpCodes.Ldloc_1:OpCodes.Ldarg_0));
        code.Insert(at+1,new CodeInstruction(OpCodes.Call,target));
        return code;
    }
    static float Begin(float raw,Battle b){
        if(!armed)return raw;
        try{
            bool local=b!=null&&b.Pointer!=IntPtr.Zero&&!b._isMultiplayerGame&&(b.ScenarioModes&ScenarioModes.Skirmish)!=0;
            float value=timeline.Begin(local?b.Pointer:0,local?b.CurrentTick:0,local,raw);
            if(timeline.Engaged)Plugin.Logbook.LogInfo($"Chaos | relic time local skirmish tick={b.CurrentTick} hz={RelicTimeline.Hz}");
            return value;
        }catch(Exception e){
            Plugin.Warn("relic time start",e);
            return timeline.Begin(0,0,false,raw);
        }
    }
    static float Poll(float raw,Battle b)=>Read(raw,b,false);
    static float Book(float raw,Battle b)=>Read(raw,b,true);
    static float Read(float raw,Battle b,bool booking){
        if(!armed||!timeline.Engaged)return raw;
        try{
            if(b==null||!timeline.Owns(b.Pointer))return raw;
            return timeline.Read(b.Pointer,b.CurrentTick,booking,raw);
        }catch(Exception e){
            Plugin.Warn("relic time read",e);
            return timeline.Last;
        }
    }
}
