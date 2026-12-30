// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
namespace Demeisen.Chaos;

// The native result is authoritative. Local wins are often submitted with
// zero itemized XP. Require a matching native award and current summary in
// that path. Never infer victory from XP, time, damage, or a destroyed HQ.
internal readonly record struct LocalOutcome(
    bool Solo,bool Normal,bool Playing,bool Human,bool OwnerCurrent,bool AwardVerified,bool Current,bool Settled,
    bool TransmissionFailed,bool Draw,bool Winner,int Winners,string End,string Result,int LocalTeam,int[] Teams,
    int PreviousXp,int CurrentXp,int NativeAwards,bool ZeroVerified){
    internal int Points{
        get{
            if(!Solo||!Normal||!Playing||!Human||!OwnerCurrent||!AwardVerified||!Current||!Settled||
               TransmissionFailed||Draw||Winners<=0||End!="OutcomeFulfilled"||
               Teams==null||Teams.Length==0||LocalTeam<0||PreviousXp<0||CurrentXp<PreviousXp||
               NativeAwards!=1||(CurrentXp==PreviousXp&&!ZeroVerified))return 0;
            bool local=false;
            var unique=new HashSet<int>();
            foreach(int team in Teams){
                if(team<0||!unique.Add(team))return 0;
                local|=team==LocalTeam;
            }
            if(Result=="MatchVictory"?local!=Winner:Result=="TeamLost"?local==Winner:true)return 0;
            return Winner?3:1;
        }
    }
}

internal static class WinKeys{
    internal static string Hash(string text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    internal static string Owner(string user)=>string.IsNullOrWhiteSpace(user)?null:Hash("Chaos Undivided/1/faction_6/"+user);
    internal static bool Valid(string key){
        if(key==null||key.Length!=64)return false;
        foreach(char c in key)if(c is not (>= '0' and <= '9' or >= 'a' and <= 'f'))return false;
        return true;
    }
    // A nonce is allocated at local battle admission, never on the result
    // screen. A stable game id, when available, also survives a process retry.
    internal static string Match(string owner,string id,Guid nonce){
        if(!Valid(owner)||nonce==Guid.Empty)return null;
        var anchor=string.IsNullOrWhiteSpace(id)?"session/"+nonce.ToString("N"):"native/"+id;
        return Hash(owner+"/"+anchor);
    }
}
