// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
namespace Demeisen.Chaos;

// One battle ticket per observed local admission. Rewinding, switching
// identities or receiving another page cannot create a second receipt.
internal sealed class WinCampaign {
    readonly WinTrack track;
    readonly WinScope scope;
    readonly HashSet<LocalBattle> opened=new();
    string cachedFor;
    int cachedXp;
    WinBalance cached;
    internal bool IsTrial=>scope.IsTrial;
    internal WinCampaign(WinTrack track,WinScope scope){
        this.track=track;
        this.scope=scope;
    }
    internal void Invalidate(){cachedFor=null;cached=default;}
    internal WinBalance Preview(string user,int xp){
        if(string.IsNullOrWhiteSpace(user)||xp<0)return default;
        if(cachedFor==user&&cachedXp==xp&&cached.Valid)return cached;
        Invalidate();
        var value=new WinJournal(track,scope.Folder,scope.Key(user)).Preview(xp);
        cachedFor=user;cachedXp=xp;cached=value;
        return value;
    }
    internal WinMatch Begin(LocalBattle local,string account,LevelRead native,int team,string gameId){
        if(!local.Eligible||string.IsNullOrWhiteSpace(account)||!native.Valid||team<0||native.Experience<0||
            opened.Contains(local))return null;
        Invalidate();
        var initial=Preview(account,native.Experience);
        if(!initial.Valid||!opened.Add(local))return null;
        string owner=scope.Key(account);
        var journal=new WinJournal(track,scope.Folder,owner);
        string id=ValidGameId(gameId);
        string key=WinKeys.Match(owner,id,Guid.NewGuid());
        return new WinMatch(this,journal,initial,local,account,team,id,key,native.Experience);
    }
    internal static string ValidGameId(string value)=>Guid.TryParse(value,out var g)&&g!=Guid.Empty?g.ToString("N"):null;
}

internal sealed class WinMatch {
    readonly WinCampaign campaign;
    readonly WinJournal journal;
    readonly LocalBattle opener;
    readonly string account,nativeId,key;
    readonly int team,initialXp;
    internal readonly WinBalance Opening;
    internal Settlement Posted{get;private set;}
    internal bool Finished=>Posted.Balance.Valid;
    internal bool NativeId=>nativeId!=null;
    internal WinScore Current=>Finished?Posted.Balance.Score:Opening.Score;
    internal WinMatch(WinCampaign campaign,WinJournal journal,WinBalance start,LocalBattle local,
        string account,int team,string id,string token,int xp){
        this.campaign=campaign;this.journal=journal;Opening=start;opener=local;
        this.account=account;this.team=team;nativeId=id;key=token;initialXp=xp;
    }
    internal bool Matches(LocalBattle local,string user,int self,string id)=>
        local==opener&&user==account&&self==team&&(nativeId==null||nativeId==WinCampaign.ValidGameId(id));
    internal Settlement Finish(LocalBattle local,string user,string id,LocalOutcome evidence){
        if(Finished)return new(Posted.Balance,0,"seen");
        if(!Matches(local,user,evidence.LocalTeam,id)||evidence.PreviousXp!=initialXp||evidence.Points==0)
            return new(Opening,0,"unverified");
        var result=journal.Commit(key,evidence);
        if(result.Balance.Valid){
            Posted=result;
            campaign.Invalidate();
        }
        return result;
    }
}

// The native progress animation can have an empty queue for several
// seconds before the actual bar begins. Keep the previous portrait then.
internal sealed class WinReveal {
    bool started,finished,shown;
    float quietAt=-1;
    // One EndBar callback may already show the NEXT level. Only a bar
    // that began on the final level is eligible for an immediate reveal.
    internal void BeginBar(bool terminal){
        if(shown)return;
        started=terminal;
        finished=false;
        quietAt=-1;
    }
    internal void EndBar(){if(started)finished=true;}
    internal bool Ready(float now,bool ready,bool reset,bool animation,bool idle,bool finalLevel,bool sameXp){
        if(shown)return true;
        if(!finalLevel||reset){started=finished=false;}
        if(animation&&finalLevel&&idle&&!reset)started=true;
        if(!ready||reset||animation||!idle||!finalLevel||!float.IsFinite(now)){
            quietAt=-1;
            return false;
        }
        if(quietAt<0||now<quietAt)quietAt=now;
        // Native skip or no bar (including an unaltered native XP value).
        if(finished||sameXp||now-quietAt>=4f)shown=true;
        return shown;
    }
}