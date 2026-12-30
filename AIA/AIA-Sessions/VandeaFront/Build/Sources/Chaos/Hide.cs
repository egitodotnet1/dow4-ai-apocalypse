// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Text.Json;

namespace Demeisen.Chaos;

// This is Angron's extra researched save. It never replaces the starting
// health or armour, and the separate research for Armour of the Chosen stacks.
internal sealed record HideRules(string topic,string unit,int period,int seconds,
                                 double chance,double regenChance,float hpPerSecond) {
    internal const string Topic="res_dae_wargear_angron2",Body="unit_dae_primarch_angron";
    internal static HideRules Read(string file){
        using var json=JsonDocument.Parse(File.ReadAllBytes(file));
        var root=json.RootElement;
        var settings=root.GetProperty("chaos_hide").Deserialize<HideRules>();
        var holders=root.GetProperty("holder_requires").GetProperty(Topic);
        if(settings!=new HideRules(Topic,Body,3,2,.5,.1,1500)||
           holders.GetArrayLength()!=1||holders[0].GetString()!=Body||
           root.GetProperty("caps").GetProperty("unit_max").GetProperty(Body).GetInt32()!=1||
           !root.GetProperty("research").TryGetProperty(Topic,out _)||
           root.GetProperty("ua_effects").TryGetProperty(Topic,out _)||
           root.GetProperty("stats_route").TryGetProperty(Topic,out _))
            throw new InvalidDataException("Angron save or holder mismatch");
        return settings;
    }
}

// The native cap allows one living Angron per Chaos slot. Keep the squad,
// member and damage model together so replacements never inherit a roll.
internal readonly record struct Bearer(int Slot,int Squad,int Member,int Model) {
    internal bool Valid=>Slot is >=1 and <=8 && Squad>=0 && Member>=0 && Model>=0;
}
internal readonly record struct HideRoll(bool Guard,bool Mending);
internal readonly record struct HideWindow(IntPtr Game,int Seed,int Sample,Bearer Who,long Until) {
    internal bool Covers(IntPtr game,int seed,int tick,int target)=>
        game!=IntPtr.Zero&&game==Game&&seed==Seed&&Who.Valid&&Who.Squad==target&&
        tick>=Sample&&tick<(long)Sample+HideClock.Hz&&tick<Until;
}
internal readonly record struct HidePulse(HideWindow Window,float Restore,bool Roll,HideRoll Choice);

internal sealed class HideClock {
    internal const int Hz=16;
    readonly HideRules rule;
    Bearer who;
    IntPtr game;
    int seed,start,last;
    HideRoll roll;
    Random draws;
    internal HideClock(HideRules rule){this.rule=rule;}
    internal void Forget(){game=IntPtr.Zero;draws=null;who=default;roll=default;}
    internal HideRoll Draw(Random source)=>new(source.NextDouble()<rule.chance,source.NextDouble()<rule.regenChance);
    internal static bool Alive(float hp,float maximum)=>hp>0&&hp<=maximum&&float.IsFinite(maximum);
    // Called once per simulation second. Repeated, missing or invalid inputs
    // cannot award an extra pulse. The last heal belongs to the previous cycle.
    internal HidePulse Step(IntPtr battle,int randomSeed,int tick,Bearer current,float hp,float maximum){
        if(battle==IntPtr.Zero||!current.Valid||tick<0||!Alive(hp,maximum)){
            Forget();return default;
        }
        bool same=game==battle&&randomSeed==seed&&current==who;
        if(same&&last==tick)return new(Window(tick),0,false,roll);
        bool fresh=!same||(long)tick-last!=Hz;
        float give=!fresh&&roll.Mending?MathF.Min(maximum-hp,rule.hpPerSecond):0;
        if(fresh){
            game=battle;seed=randomSeed;who=current;
            // A separate random sequence per activation. Never advance battle RNG.
            int stream=unchecked((((seed*397+who.Slot)*397+who.Squad)*397+who.Member)*397+tick);
            draws=new Random(stream);
        }
        last=tick;
        bool renew=fresh||tick-start==rule.period*Hz;
        if(renew){start=tick;roll=Draw(draws);}
        return new(Window(tick),give,renew,roll);
    }
    HideWindow Window(int tick)=>new(game,seed,tick,who,roll.Guard?(long)start+rule.seconds*Hz:0);
}
