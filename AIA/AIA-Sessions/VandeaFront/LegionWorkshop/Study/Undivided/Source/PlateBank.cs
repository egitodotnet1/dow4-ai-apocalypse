// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Security.Cryptography;
namespace Demeisen.Chaos;

// Tables are compiled in this profile only. No archive path or input string is
// used to select a file. The decoder is usable without loading Unity.
internal static partial class PlateBank {
    internal sealed record Card(string Actor,string Name,int FallbackSlots,int Side,string Stamp);
    internal static Card For(string key){
        if(key==null||(!key.StartsWith("cr_",StringComparison.Ordinal)&&!key.StartsWith("lw_",StringComparison.Ordinal)))return null;
        if(!Sheet.TryGetValue(key,out var d))throw new InvalidDataException("Unknown Legion body");
        return d;
    }
    internal static int Lease(Recipe d,string actor){
        var page=For(d.Key);
        if(page==null)return d.Slots;
        if(d.Key=="lw_crowned" && page.Actor=="unit_cha_keeper_of_secrets" && d.Slots==1 &&
           d.Units.Count==2 && d.Units.Contains("unit_dae_keeper_of_secrets") &&
           d.Units.Contains(page.Actor) && d.Units.Contains(actor))return page.FallbackSlots;
        if(d.Key=="cr_chaoslord"){
            if(page.Actor!="unit_cha_lord_terminator"||d.Slots!=1||!d.Units.Contains(actor)||
               !d.Units.SetEquals(new string[]{"unit_cha_lord_terminator","unit_cha_csm_abaddon"}))
                throw new InvalidDataException("Mixed armour leases");
            return actor switch{
                "unit_cha_lord_terminator"=>15,
                "unit_cha_csm_abaddon"=>15,
                _=>throw new InvalidDataException("Other material set")};
        }
        if(d.Key=="cr_chaosmarine_boltgun"){
            if(page.Actor!="unit_cha_marine"||d.Slots!=1||!d.Units.Contains(actor)||
               !d.Units.SetEquals(new string[]{"unit_cha_marine","unit_cha_emc_tormentor"}))
                throw new InvalidDataException("Mixed armour leases");
            return actor switch{
                "unit_cha_marine"=>17,
                "unit_cha_emc_tormentor"=>17,
                _=>throw new InvalidDataException("Other material set")};
        }
        if(d.Key=="cr_lordkhorne"){
            if(page.Actor!="unit_cha_lord_khorne"||d.Slots!=1||!d.Units.Contains(actor)||
               !d.Units.SetEquals(new string[]{"unit_cha_lord_khorne","unit_cha_csm_champion"}))
                throw new InvalidDataException("Mixed armour leases");
            return actor switch{
                "unit_cha_lord_khorne"=>1,
                "unit_cha_csm_champion"=>1,
                _=>throw new InvalidDataException("Other material set")};
        }
        if(d.Key=="cr_lordnurgle"){
            if(page.Actor!="unit_cha_lord_nurgle"||d.Slots!=1||!d.Units.Contains(actor)||
               !d.Units.SetEquals(new string[]{"unit_cha_lord_nurgle","unit_cha_dgu_cleaver"}))
                throw new InvalidDataException("Mixed armour leases");
            return actor switch{
                "unit_cha_lord_nurgle"=>1,
                "unit_cha_dgu_cleaver"=>17,
                _=>throw new InvalidDataException("Other material set")};
        }
        if(d.Key=="cr_lordslaanesh"){
            if(page.Actor!="unit_cha_lord_slaanesh"||d.Slots!=1||!d.Units.Contains(actor)||
               !d.Units.SetEquals(new string[]{"unit_cha_lord_slaanesh","unit_cha_emc_flawless_blade"}))
                throw new InvalidDataException("Mixed armour leases");
            return actor switch{
                "unit_cha_lord_slaanesh"=>1,
                "unit_cha_emc_flawless_blade"=>17,
                _=>throw new InvalidDataException("Other material set")};
        }
        if(d.Key=="cr_lordtzeentch"){
            if(page.Actor!="unit_cha_rise_tzeentch"||d.Slots!=1||!d.Units.Contains(actor)||
               !d.Units.SetEquals(new string[]{"unit_cha_rise_tzeentch","unit_cha_tso_khopesh"}))
                throw new InvalidDataException("Mixed armour leases");
            return actor switch{
                "unit_cha_rise_tzeentch"=>15,
                "unit_cha_tso_khopesh"=>17,
                _=>throw new InvalidDataException("Other material set")};
        }
        if(d.Key=="cr_sorcerer"){
            if(page.Actor!="unit_cha_sorcerer"||d.Slots!=1||!d.Units.Contains(actor)||
               !d.Units.SetEquals(new string[]{"unit_cha_sorcerer","unit_cha_dgu_sorcerer","unit_cha_emc_sorcerer","unit_cha_tso_sorcerer"}))
                throw new InvalidDataException("Mixed armour leases");
            return actor switch{
                "unit_cha_sorcerer"=>13,
                "unit_cha_dgu_sorcerer"=>13,
                "unit_cha_emc_sorcerer"=>13,
                "unit_cha_tso_sorcerer"=>13,
                _=>throw new InvalidDataException("Other material set")};
        }
        if(page.Actor!=actor||d.Slots!=1||!d.Units.Contains(actor)||d.Units.Count!=1)
            throw new InvalidDataException("Unrelated Legion body");
        return page.FallbackSlots;
    }
    internal static string Figure(string unit)=>unit switch{
        "unit_cha_csm_abaddon"=>"unit_cha_lord_terminator",
        "unit_cha_csm_champion"=>"unit_cha_lord_khorne",
        "unit_cha_dgu_blight_launcher"=>"unit_cha_plague_marine",
        "unit_cha_dgu_champion"=>"unit_cha_plague_marine",
        "unit_cha_dgu_cleaver"=>"unit_cha_lord_nurgle",
        "unit_cha_dgu_melta"=>"unit_cha_plague_marine",
        "unit_cha_dgu_mortarion"=>"unit_dae_daemon_prince_nurgle",
        "unit_cha_dgu_plague_dreadnought"=>"unit_cha_dreadnought",
        "unit_cha_dgu_poxwalker"=>"unit_dae_plague_bearers",
        "unit_cha_dgu_rot_raptor"=>"unit_cha_raptor",
        "unit_cha_dgu_sorcerer"=>"unit_cha_sorcerer",
        "unit_cha_dgu_spewer"=>"unit_cha_plague_marine",
        "unit_cha_emc_blastmaster"=>"unit_cha_noise_marine",
        "unit_cha_emc_flawless_blade"=>"unit_cha_lord_slaanesh",
        "unit_cha_emc_kakophonist"=>"unit_cha_noise_marine",
        "unit_cha_emc_legionary"=>"unit_cha_noise_marine",
        "unit_cha_emc_sonic_dreadnought"=>"unit_cha_dreadnought",
        "unit_cha_emc_sorcerer"=>"unit_cha_sorcerer",
        "unit_cha_emc_tormentor"=>"unit_cha_marine",
        "unit_cha_tso_cabalist"=>"unit_cha_psyker",
        "unit_cha_tso_exalted"=>"unit_cha_psyker",
        "unit_cha_tso_khopesh"=>"unit_cha_rise_tzeentch",
        "unit_cha_tso_magnus"=>"unit_dae_daemon_prince_tzeentch",
        "unit_cha_tso_sorcerer"=>"unit_cha_sorcerer",
        "unit_cha_tso_sorcerous_dreadnought"=>"unit_cha_dreadnought",
        _=>unit};
    internal static bool Portrait(string actor)=>actor!=null&&Portraits.Contains(actor);
    internal static int Length(int n){
        if(n!=1024&&n!=2048)throw new InvalidDataException("Plate size");
        int bytes=0;
        for(;n>=1;n>>=1){int blocks=(n+3)>>2;bytes+=blocks*blocks*16;}
        return bytes;
    }
    internal static void Read(string dir,Card d,Action<int,int,byte[]> own){
        using var f=new FileStream(Path.Combine(dir,"Legion","Metal",d.Name+".bc3"),
            FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan);
        Read(f,d,own);
    }
    internal static void Read(Stream f,Card d,Action<int,int,byte[]> own){
        int bytes=Length(d.Side);
        if(!f.CanSeek||!f.CanRead||f.Position!=0||f.Length!=16L+3*bytes)
            throw new InvalidDataException("Armour extent");
        using(var hash=SHA256.Create()){
            if(!string.Equals(Convert.ToHexString(hash.ComputeHash(f)),d.Stamp,StringComparison.Ordinal))
                throw new InvalidDataException("Armour receipt "+d.Name);
        }
        f.Position=0;
        using var b=new BinaryReader(f,Encoding.ASCII,true);
        if(Encoding.ASCII.GetString(b.ReadBytes(8))!="AIApl8d1"||b.ReadInt32()!=d.Side||b.ReadInt32()!=bytes)
            throw new InvalidDataException("Armour page "+d.Name);
        for(int i=0;i<3;i++){
            var page=b.ReadBytes(bytes);
            if(page.Length!=bytes)throw new EndOfStreamException();
            own(i,d.Side,page);
        }
        if(f.Position!=f.Length)throw new InvalidDataException("More plate data");
    }
}
