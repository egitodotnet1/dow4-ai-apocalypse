// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Adapted within AIA from GuardAudio/Policy.cs (8719f5c06011).
using System;
namespace Demeisen.Chaos.Sound;
internal static class Policy {
    // Match qualified banks on token boundaries. E.g. traitor_guard must
    // never resolve to guard, or an arbitrary spotted unit to a race taunt.
    internal static string Qualify(string role,string name,string[] variants){
        if(variants==null)return role;
        string n="_"+(name??"").ToLowerInvariant().Replace('-','_').Replace(' ','_')+"_";
        foreach(string suffix in variants)
            if(n.Contains("_"+suffix+"_"))return role+"_"+suffix;
        return role;
    }
    internal static string Role(string call,string name){
        string n=(name??"").ToLowerInvariant();
        if(n.Contains("deselect")||n.Contains("declin")||n.Contains("invalid"))return "";
        if(n.Contains("spotting")||call=="Spotted")return "spotting";
        if(n.Contains("unload")||n.Contains("disembark"))return "unloadtransport";
        if(n.Contains("loadtransport")||n.Contains("load_transport")||n.Contains("embark"))return "loadtransport";
        if(n.Contains("vox_rally")||n.Contains("strafing_run"))return "ability";
        if(n.Contains("speech"))return "speech";
        if(n.Contains("crazy"))return "crazy";
        if(n.Contains("morale_restored")||n.Contains("rally"))return "morale_restored";
        if(n.Contains("under_fire")||n.Contains("underattack"))return "under_fire";
        if(n.Contains("attackground")||n.Contains("attack_ground"))return "attackground";
        if(n.Contains("strategic_point_capture"))return "strategic_point_capture";
        if(n.Contains("capture"))return "capture";
        if(n.Contains("repair"))return "repair";
        if(n.Contains("buildstructure")||n.Contains("build_structure"))return "buildstructure";
        if(n.Contains("infiltrat"))return "infiltration";
        if(n.Contains("charge"))return "charge";
        if(n.Contains("bombing"))return "bomb";
        if(n.Contains("death")||n.EndsWith("_die"))return "die";
        if(n.Contains("select")||n.EndsWith("_sel"))return "selection";
        if(n.Contains("unit_complete"))return "unit_complete";
        if(n.Contains("damage")&&call!="NoDamage")return "damage";
        if(n.Contains("combat"))return "combat";
        if(n.Contains("sprint")||n.EndsWith("_run"))return "run";
        if(n.Contains("morale"))return "morale";
        if(n.EndsWith("_move"))return "move";
        if(n.EndsWith("_attack"))return "attack";
        return call switch{
            "Spawn"=>"unit_complete","Move"=>"move","Attack"=>"attack",
            "Retreat" or "RetreatGroup" or "LosingEncounter"=>"morale",
            "WinningEncounter"=>"morale_restored","Ability"=>"ability",
            "Attach"=>"join","Detach"=>"detach",_=>""
        };
    }
    internal static string Effect(string name,string kind){
        string n=(name??"").ToLowerInvariant();
        if(!n.StartsWith("sfx_coll_")||n.Contains("loop")||n.Contains("impact")||n.Contains("ui_"))return "";
        if(kind=="Engine"||kind=="Movement"){
            if(n.EndsWith("_start"))return "fx_start";
            if(n.EndsWith("_stop"))return "fx_stop";
            if(n.EndsWith("_move")||n.EndsWith("_step")||n.EndsWith("_footstep"))return "fx_move";
        }
        if(kind=="Weapon"&&(n.EndsWith("_shoot")||n.EndsWith("_fire")||n.EndsWith("_shot")))return "fx_fire";
        if(kind=="Death"&&(n.EndsWith("_death")||n.EndsWith("_die")))return "fx_die";
        return "";
    }
}
