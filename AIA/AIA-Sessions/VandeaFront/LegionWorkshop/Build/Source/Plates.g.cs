// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Fixed local private binding. No run-time file discovery.
using System;
using System.Collections.Generic;
namespace Demeisen.Chaos;
internal static partial class PlateBank {
    internal static readonly Dictionary<string,Card> Sheet=new(StringComparer.Ordinal){
        ["lw_ivory"]=new("unit_dae_keeper_of_secrets","lw_ivory",1,2048,"EEE3AD17B2AD7804340493449385D660D477A48D63521683D070206148B5A651"),
        ["lw_crowned"]=new("unit_cha_keeper_of_secrets","lw_crowned",1,2048,"7D9015E4FCA88638E15F18C05AD48A625F940F8F5D35B81489CFA830C7CC9E22"),
        ["lw_oracle"]=new("unit_cha_titan_oracle","lw_oracle",1,2048,"4530ECD42507D86044C47CFC8320E051081BA848C51ABE9783C392F897240A33"),
        ["lw_myrmidon"]=new("unit_cha_knight_myrmidon","lw_myrmidon",1,2048,"A2220BD9D7F836C66E1AAC88E85E5C30DE3E90A8665E8BDD158D6C67767915B8"),
        ["lw_brass"]=new("unit_cha_knight_despoiler","lw_brass",1,2048,"CA7E1B5C50E4EF6AF73FF1C6E7BC1AA0A79CF0994262FD466288D0EC01D85E5D"),
        ["lw_mire"]=new("unit_cha_knight_nurglite","lw_mire",1,2048,"6DA27B2DC3C3C5CABE81A73289DAF7ACD687F98A8B40153B4BEB83508E6948FA"),
        ["lw_fulgrim"]=new("unit_cha_primarch_fulgrim","lw_fulgrim",1,2048,"99ED4EB9C6F3907F59F240DF49C5393F47C4D317D394D911A9D044B43AB4B150"),
        ["lw_siege"]=new("unit_cha_siege_howitzer","lw_siege",1,2048,"72C60D6875668F08FF32899B6D873CCDDCFB56F96FD332668E6F46228D8B2D15"),
        ["cr_chaosmarine_boltgun"]=new("unit_cha_marine","chaosmarine_boltgun",17,1024,"DC4E52CB628D254D34049A47532F0B067B47E57DE1A33B2EECF1D2E90B7D8019"),
        ["cr_cultist_autogun"]=new("unit_cha_rise_rifles","cultist_autogun",13,1024,"E62B32A168CEECA85848F5F945EE6354BEDD182609CA62B5FF3FFA3E31FB8AAC"),
        ["cr_berzerker_chainaxe"]=new("unit_cha_khorne_berserker","berzerker_chainaxe",17,1024,"8C81DDEB3BD67D0E1B020B2C18F0E0D7D131FB6FD7A67101BCF96AD42D8D3EE2"),
        ["cr_terminator_combi"]=new("unit_cha_terminator","terminator_combi",1,1024,"6DE23258FAA0AC17023E701C953670196D7FA180DA1D0CDEF59CB498DCE240E8"),
        ["cr_bzkterminator_combi"]=new("unit_cha_terminator_khorne","bzkterminator_combi",15,1024,"F9ACCD266E961ED68C70C468264EF6239016A2B0E97E0B7EA17E32B48C3ABE76"),
        ["cr_nurterminator_combi"]=new("unit_cha_rise_blightguard","nurterminator_combi",15,1024,"B51A6550BC9102FF1DD44227725943755CB95D538F46BB0419F521F45040D7CD"),
        ["cr_slaterminator_combi"]=new("unit_cha_rise_ecstatic_guard","slaterminator_combi",15,1024,"F8FC59AB44492E32AF6A9A00827BB31CCD5AED18E32831FE87B835378C9B4746"),
        ["cr_tzeterminator_combi"]=new("unit_cha_rise_coven_guard","tzeterminator_combi",15,1024,"A213C3E8C021BD395C6C1C009948537C48449816192747B17D36752DEF52A26C"),
        ["cr_sorcerer"]=new("unit_cha_sorcerer","sorcerer",13,1024,"5746E2EE5A2D360E1E8B03EAD9F4FFFA07968DA48BE0F1D1C608D68F7A7B4EE1"),
        ["cr_chaoslord"]=new("unit_cha_lord_terminator","chaoslord",15,1024,"646F7FC0349961850AE30AD2002CB14FA8A2B56C0D6FDA3774D6830A12063200"),
        ["cr_lordkhorne"]=new("unit_cha_lord_khorne","lordkhorne",1,1024,"7919B651B8ACB35F8B14F6603C7FCDDF9883BEDBCF04631C51D417305A443D5D"),
        ["cr_lordnurgle"]=new("unit_cha_lord_nurgle","lordnurgle",1,1024,"49B260657FEBFA9BE869A60AD8BBCE44A5B0818161B234F77529AC1439A5E52F"),
        ["cr_lordslaanesh"]=new("unit_cha_lord_slaanesh","lordslaanesh",1,1024,"78B095A8E361912CC728527C6106EC07A3DF7181D14C32D717B720F0DDC9173E"),
        ["cr_lordtzeentch"]=new("unit_cha_rise_tzeentch","lordtzeentch",15,1024,"6254AEA6DB4BB0574EBC1EFF7CF747B64718BEAABADC55AEB82361F8BB41B209"),
        ["cr_dreadnought_af"]=new("unit_cha_rise_dreadnought","dreadnought_af",9,1024,"F0ED92C28B078AC414752B3BDC8FB3DE0354E4FC9BDC9F2E9D1837C37E8AA6C6"),
        ["cr_bzkdreadnought_cc"]=new("unit_cha_rise_butcher","bzkdreadnought_cc",9,1024,"14207922AC36F1FEFE4EE04E5BA86464FD848A4D1D6D5C448003D62E501B2782"),
        ["cr_leviathan_ad"]=new("unit_cha_rise_leviathan","leviathan_ad",9,1024,"0988D8402F5440E7653D93E0DE41BDEB98B5630CEE01C7F0ADDB6366A84E8875"),
        ["cr_bzkleviathan_ad"]=new("unit_cha_rise_red_leviathan","bzkleviathan_ad",9,1024,"91BCB685020E56717A3B0DFF459BDDBF1294FD2B73941523840C0B23791F4B92"),
    };
    static readonly HashSet<string> Portraits=new(StringComparer.Ordinal){

        "unit_cha_marine",
        "unit_cha_rise_rifles",
        "unit_cha_khorne_berserker",
        "unit_cha_terminator",
        "unit_cha_terminator_khorne",
        "unit_cha_rise_blightguard",
        "unit_cha_rise_ecstatic_guard",
        "unit_cha_rise_coven_guard",
        "unit_cha_sorcerer",
        "unit_cha_lord_terminator",
        "unit_cha_lord_khorne",
        "unit_cha_lord_nurgle",
        "unit_cha_lord_slaanesh",
        "unit_cha_rise_tzeentch",
        "unit_cha_rise_dreadnought",
        "unit_cha_rise_butcher",
        "unit_cha_rise_leviathan",
        "unit_cha_rise_red_leviathan",
    };
}
