// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Globalization;
using System.Text.Json;
namespace Demeisen.Chaos;

internal readonly record struct WinScore(int Rank,long Numerator,int Denominator,int Lower,int Upper){
    internal bool Valid=>Rank>=1&&Rank<=WinTrack.Count&&Denominator>0;
    internal bool Complete=>Valid&&Rank==WinTrack.Count;
    internal float Fraction=>!Valid?0:Complete?1:
        (float)((double)(Numerator-(long)Lower*Denominator)/((Upper-Lower)*Denominator));
    internal int WinsLeft=>Valid?(int)((WinTrack.Cap*Denominator-Numerator+3L*Denominator-1)/(3L*Denominator)):0;
    internal string Display=>!Valid?"":((decimal)Numerator/Denominator).ToString("0.###",CultureInfo.InvariantCulture);
}

// XP identifies an existing player's starting position exactly once. All
// later progress adds integer battle points to that immutable fraction.
internal sealed class WinTrack {
    internal const int Count=42,Cap=126;
    internal const string Roster="2b4dcd7e1cd595fb572511fd1dbf32ca2ae7e5f848a9deaa6315ae83e23bb45b";
    internal const string Schedule="1bcce1e4e77e47d55c3488b93110bc6af7d8972f4eb211a4f2196c7291f01559";
    readonly int[] thresholds=new int[Count+1];
    readonly RankBook book;
    internal int Required(int rank)=>rank>=1&&rank<=Count?thresholds[rank]:throw new ArgumentOutOfRangeException(nameof(rank));
    internal WinTrack(RankBook roster,byte[] raw){
        if(roster==null||raw==null||!string.Equals(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(raw)),Schedule,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("win schedule bytes");
        book=roster;
        using var data=JsonDocument.Parse(raw);
        var s=data.RootElement;
        if(s.GetProperty("schema").GetInt32()!=1||s.GetProperty("faction").GetInt32()!=6||
           s.GetProperty("xpKey").GetString()!="faction_6"||s.GetProperty("win").GetInt32()!=3||
           s.GetProperty("loss").GetInt32()!=1||s.GetProperty("cap").GetInt32()!=Cap||
           s.GetProperty("rosterSha256").GetString()!=Roster||
           s.GetProperty("rows").GetArrayLength()!=Count||RankBook.Last!=Count)
            throw new InvalidDataException("win schedule metadata");
        int ordinal=0;
        foreach(var row in s.GetProperty("rows").EnumerateArray()){
            int rank=row.GetProperty("rank").GetInt32();
            int points=row.GetProperty("points").GetInt32();
            if(rank!=++ordinal||points!=(rank<22?rank-1:rank)*3)
                throw new InvalidDataException("win schedule order");
            thresholds[rank]=points;
        }
    }
    internal WinScore Resolve(int seedXp,int earned){
        if(seedXp<0||earned<0||earned>Cap+2)return default;
        int start=book.Rank(seedXp);
        if(start<=0)return default;
        int den=1;
        long num=Cap;
        if(start<Count){
            int low=book.At(start).XP;
            den=book.At(start+1).XP-low;
            if(den<=0)return default;
            num=(long)thresholds[start]*den+((long)seedXp-low)*(thresholds[start+1]-thresholds[start]);
        }
        num=Math.Min((long)Cap*den,num+(long)earned*den);
        int rank=start;
        while(rank<Count&&num>=(long)thresholds[rank+1]*den)rank++;
        return new WinScore(rank,num,den,thresholds[rank],rank==Count?Cap:thresholds[rank+1]);
    }
}
