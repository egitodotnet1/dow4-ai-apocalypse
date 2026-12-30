// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Text.Json;

namespace Demeisen.Chaos;

// Keep the exact model identity used by TitanWalk, ShieldBN and the Foundry.
// A faction comes from the native player slot. The legacy "am" prefix is not a team.
internal static class TraitorEngines {
    internal const string Banelord="unit_am_titan_banelord";
    internal const string Oracle="unit_cha_titan_oracle", Myrmidon="unit_cha_knight_myrmidon";
    internal const string Brass="unit_cha_knight_despoiler", Mire="unit_cha_knight_nurglite";
    internal const string Fulgrim="unit_cha_primarch_fulgrim";
    internal const int Count=6;
    internal static int Unlock(string id)=>id switch {Banelord=>21,Oracle or Fulgrim=>22,Myrmidon or Brass or Mire=>20,_=>0};
    internal static bool Is(string id)=>Unlock(id)!=0;
    internal static string Works(string id)=>id switch {
        Banelord or Myrmidon=>"bdg_cha_machine_pit_s1",Oracle or Brass or Mire or Fulgrim=>"bdg_cha_greater_sacrificial_circle_s1",
        _=>throw new ArgumentOutOfRangeException(nameof(id))};
    internal static string Tech(string id)=>id switch {
        Banelord or Oracle or Myrmidon or Brass or Mire or Fulgrim=>"res_cha_projectiles",
        _=>throw new ArgumentOutOfRangeException(nameof(id))};
    internal static bool Enrolled(string id,int level){
        int rank=Unlock(id);
        return rank!=0 && rank==level;
    }
    internal static void Verify(RankBook book){
        foreach(string key in new[]{Banelord,Oracle,Myrmidon,Brass,Mire,Fulgrim}){
            var card=book.Info(key);
            if(book.Required(key)!=Unlock(key)||card.Kind!="Titan"||
               book.TrainingRank(key)!=0||card.Match.Length<2)
                throw new InvalidDataException("Traitor engine registration "+key);
        }
    }
}
