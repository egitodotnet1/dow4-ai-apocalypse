// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
namespace Demeisen.Chaos;

// A displayed level alone cannot identify the native migration
// track. Require native faction attribution, agreement with the result screen,
// verified threshold semantics and survival across a normal restart.
internal sealed record TrackEvidence(int Faction,bool Distinct,bool Marines,bool Daemons,bool Persisted,bool Ordinal){
    internal static readonly TrackEvidence Unknown=new(0,false,false,false,false,false);
    internal bool Verified=>Faction==6&&Distinct&&Marines&&Daemons&&Persisted;
    internal bool ApprovedLevel=>Verified&&Ordinal;
}
internal readonly record struct LevelRead(int Rank,float Fraction,int Experience=-1){
    internal static LevelRead FromExperience(RankBook book,int xp){
        int rank=book.Rank(xp);
        if(rank<1)return default;
        if(rank==RankBook.Last)return new(rank,1f,xp);
        int start=book.At(rank).XP,stop=book.At(rank+1).XP;
        return new(rank,(xp-start)/(float)(stop-start),xp);
    }
    internal bool Matches(RankBook book)=>Valid&&Experience>=0&&FromExperience(book,Experience)==this;
    internal bool Valid=>Rank>=1&&Rank<=RankBook.Last&&float.IsFinite(Fraction)&&Fraction>=0&&Fraction<=1;
}
internal readonly record struct LocalBattle(long Battle,long Seed,long Generation,int Slot,int Faction,bool Human,bool Solo,bool Skirmish){
    internal bool Eligible=>Battle!=0&&Generation>=0&&Slot>0&&Slot<=8&&Faction==6&&Human&&Solo&&Skirmish;
}
internal readonly record struct EarnedResult(long Generation,bool Current,bool Confirmed,bool Failed,
    int Before,int After,int OldLevel,int NewLevel,int Base,int Bonus);
internal sealed class EarnedRank{
    internal readonly RankBook Book;
    internal readonly TrackEvidence Evidence;
    internal readonly LocalBattle Owner;
    internal readonly int Start;
    internal readonly LevelRead Read;
    readonly int ordinal;
    internal EarnedRank(RankBook book,TrackEvidence proof,LocalBattle battle,int start,LevelRead read,int effective=0){
        ordinal=effective;
        Book=book;Evidence=proof;Owner=battle;Start=start;Read=read;
    }
    internal int Earned{
        get{
            if(Start<0||!Owner.Eligible||!Evidence.Verified||!Read.Valid)return 0;
            if(Read.Experience>=0){
                if(!Read.Matches(Book))return 0;
                return ordinal==0?Read.Rank:ordinal>=1&&ordinal<=RankBook.Last?ordinal:0;
            }
            return Read.Experience==-1&&Evidence.ApprovedLevel?Read.Rank:0;
        }
    }
    internal bool Controls(LocalBattle local,int tick)=>Earned>0&&local==Owner&&tick>=Start;
    internal bool Deny(LocalBattle local,int tick,string id)=>Controls(local,tick)&&Book.Locked(id,Earned);
    internal string Requirement(string id){
        int required=Book.Required(id);
        if(required<=1)return "";
        return Earned==0?"Chaos rank "+required+"  •  Preview":
            required>Earned?"Requires Chaos rank "+required+"  •  Current rank "+Earned:
            "Chaos rank "+required+" reached  •  Match requirements apply";
    }
    internal bool Confirm(EarnedResult result,out int oldRank,out int newRank)=>
        Validate(result,false,out oldRank,out newRank);
    internal bool Confirm(EarnedResult result,FactionGain gain,string key,out int oldRank,out int newRank){
        oldRank=newRank=0;
        return gain.Joins(Owner,key,result)&&Validate(result,true,out oldRank,out newRank);
    }
    bool Validate(EarnedResult result,bool service,out int oldRank,out int newRank){
        oldRank=newRank=0;
        if(!Owner.Eligible||!Evidence.Verified||!result.Current||result.Generation!=Owner.Generation||
           result.Failed||result.Before<0||result.After<result.Before)return false;
        if(!service&&(!result.Confirmed||result.Base<0||result.Bonus<0||
           result.After-result.Before!=(long)result.Base+result.Bonus))return false;
        if(Earned>0&&Read.Experience>=0&&result.Before!=Read.Experience)return false;
        int from=Book.Rank(result.Before),to=Book.Rank(result.After);
        int Shown(int rank)=>Evidence.Ordinal?rank:Book.At(rank).NativeLabel;
        if(result.OldLevel!=Shown(from)||result.NewLevel!=Shown(to)||Earned!=0&&from!=Read.Rank)return false;
        oldRank=from;newRank=to;return true;
    }
}

// The native game can award a single faction delta with no itemized
// breakdown. A numeric level, a price or an animation never earns XP.
internal readonly record struct FactionGain(long Generation,int Faction,bool Local,bool Failed,
    int Count,string Key,int Before,int Amount){
    internal static bool IsChaos(string key)=>key is "faction_6" or "faction_chaos";
    internal bool Joins(LocalBattle owner,string expected,EarnedResult result){
        if(!owner.Eligible||owner.Generation!=Generation||Faction!=owner.Faction||!Local||Failed||
           Count!=1||!IsChaos(expected)||Key!=expected||Before<0||Amount<0||result.Generation!=Generation||
           !result.Current||result.Failed||result.Before!=Before||(long)Before+Amount!=result.After)return false;
        return result.Confirmed?result.Base>=0&&result.Bonus>=0&&(long)result.Base+result.Bonus==Amount:
            result.Base==0&&result.Bonus==0;
    }
}
