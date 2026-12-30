// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
namespace Demeisen.Chaos;

// Immutable table compiled alongside the loadout operations. Display keys depend
// on the actual simulation gun. Two identical flame donors can have different arms.
internal sealed record WalkerMount(string Unit,string Name,string Guid,string Stock,string Family,
    int Offset,int Barrels,bool Main,float Near,float Far,float Cycle){
    internal bool Close=>Family=="Melee";
    internal string Id=>Unit+"_vehicle_"+Guid;
    internal int Index(int barrel)=>Offset+(barrel&int.MaxValue)%Barrels;
    internal string Contact=>Unit.EndsWith("_lord_of_change",StringComparison.Ordinal)?"Staff":"Claws";
    internal float Hold=>Cycle==0?0:Math.Max(1f/16f,Cycle-2f/16f);
    internal bool Existing=>Unit=="unit_cha_defiler"&&!Close;
    internal string FamilyFor(bool missile,bool twin,bool consecrated){
        if(Unit!="unit_cha_defiler")return Family;
        return Family switch {
            "HeavyFlame" when missile=>"Missile",
            "Autocannon" when twin=>"Lascannon",
            "Battle" when consecrated=>"Desecration",
            _=>Family
        };
    }
}

internal sealed class WalkerRole {
    internal readonly string Unit;
    internal readonly WalkerMount[] Mounts;
    internal readonly float Reach,Close;
    internal bool MeleeOnly=>Reach==0;
    internal WalkerRole(string unit,WalkerMount[] mounts){
        Unit=unit;Mounts=mounts;
        if(unit==WalkerKit.Artillery){
            if(mounts.Length!=3||mounts.Any(m=>m.Unit!=unit||m.Close||m.Barrels!=1)||
                !mounts[0].Main||mounts[0].Family!="Demolisher"||mounts[0].Offset!=0||
                mounts[0].Stock!="wpn_adm_skorpius_belleroscannon_artillery"||
                mounts[0].Near!=50||mounts[0].Far!=110||mounts[0].Cycle!=6)
                throw new InvalidDataException("siege tube");
            for(int i=1;i<=2;i++)
                if(mounts[i].Main||mounts[i].Stock!="wpn_imp_rogaldorntank_heavybolter"||
                    mounts[i].Family!="HeavyBolt"||mounts[i].Offset!=i-1||mounts[i].Near!=0||
                    mounts[i].Far!=50||mounts[i].Cycle!=0)
                    throw new InvalidDataException("siege pintle");
            Close=0;Reach=110;return;
        }
        if(Mounts.Length is <1 or >4||Mounts.Any(g=>g.Unit!=unit)||
           Mounts.Count(g=>g.Close)!=1||Mounts.Count(g=>g.Main)!=1||
           Mounts[0].Main==false||Mounts[0].Close!=(Mounts.Length==1))
            throw new InvalidDataException("combat configuration "+unit);
        Close=Mounts.Single(g=>g.Close).Far;
        Reach=Mounts[0].Close?0:Mounts[0].Far;
    }
}

internal static partial class WalkerKit {
    static readonly Dictionary<string,WalkerRole> units;
    static readonly Dictionary<string,WalkerMount> ids;
    internal const string Artillery="unit_cha_siege_howitzer";
    static WalkerKit(){
        ids=new(StringComparer.Ordinal);
        units=new(StringComparer.Ordinal);
        foreach(var g in All){
            if(!Guid.TryParseExact(g.Guid,"D",out _)||!ids.TryAdd(g.Id,g)||g.Barrels is <1 or >2||
               g.Offset is <0 or >4||!(g.Near>=0&&g.Near<g.Far&&g.Far<=(g.Unit==Artillery?110:60)&&g.Cycle>=0&&g.Cycle<=6))
                throw new InvalidDataException(g.Name);
        }
        foreach(var group in All.GroupBy(x=>x.Unit,StringComparer.Ordinal))
            units.Add(group.Key,new WalkerRole(group.Key,group.ToArray()));
        if(units.Count!=20||ids.Count!=53)throw new InvalidDataException("Legion actor coverage");
    }
    internal static bool Known(string code)=>code!=null&&units.ContainsKey(code);
    internal static WalkerRole Role(string code)=>code!=null&&units.TryGetValue(code,out var role)?role:null;
    internal static WalkerMount Mount(string id)=>id!=null&&ids.TryGetValue(id,out var mount)?mount:null;
}

// Snapshots are built on the simulation thread with one live member list. They
// become immutable before Arsenal hands them to the draw thread. A conflicting
// observation invalidates a gun through the rest of the snapshot.
internal sealed class MountedNames {
    readonly Dictionary<int,(int member,WalkerMount mount)> routes=new();
    readonly int member;
    readonly string unit;
    internal MountedNames(string code,int[] live){
        unit=code;
        member=live is {Length:1} && live[0]>0?live[0]:-1;
    }
    internal void Observe(int key,int source,string id){
        if(key<0||member<0)return;
        var spec=WalkerKit.Mount(id);
        if(source!=member||spec==null||spec.Unit!=unit){routes[key]=default;return;}
        if(!routes.TryAdd(key,(member,spec))&&routes[key]!=(member,spec))routes[key]=default;
    }
    internal WalkerMount Select(int key,int source,string code,bool melee){
        if(source!=member||code!=unit||!routes.TryGetValue(key,out var hit)||
           hit.member!=source||hit.mount==null||hit.mount.Close!=melee)return null;
        return hit.mount;
    }
}
