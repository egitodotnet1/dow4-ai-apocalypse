// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Text.Json;

namespace Demeisen.Chaos;

// Keep the exact model identity used by TitanWalk, ShieldBN and the Foundry.
// A faction comes from the native player slot. The legacy "am" prefix is not a team.
internal static class TraitorEngines {
    internal const string Banelord="unit_am_titan_banelord", Hektor="unit_am_titan_movario";
    internal const int Count=2;
    internal static int Unlock(string id)=>id switch {Banelord=>21,Hektor=>22,_=>0};
    internal static bool Is(string id)=>Unlock(id)!=0;
    internal static string Works(string id)=>id switch {
        Banelord=>"bdg_cha_machine_pit_s1",Hektor=>"bdg_dae_doom_gateway_s1",
        _=>throw new ArgumentOutOfRangeException(nameof(id))};
    internal static string Tech(string id)=>id switch {
        Banelord=>"res_cha_projectiles",Hektor=>"res_cha_hq_4",
        _=>throw new ArgumentOutOfRangeException(nameof(id))};
    internal static bool Enrolled(string id,int level){
        int rank=Unlock(id);
        return rank!=0 && rank==level;
    }
    internal static void Verify(RankBook book){
        foreach(string key in new[]{Banelord,Hektor}){
            var card=book.Info(key);
            if(book.Required(key)!=Unlock(key)||card.Kind!="Titan"||
               book.TrainingRank(key)!=0||card.Match.Length<2)
                throw new InvalidDataException("Traitor engine registration "+key);
        }
    }
}
