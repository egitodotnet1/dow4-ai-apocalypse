// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using KingArt.GameCore;
using Profile=Assets.Code.UserProfile.IUserProfileManager;
using Setup=Assets.Code.GameSetupService;
using LocalProfile=KingArt.KaosClient.Public.Data.IUserProfile;
namespace Demeisen.Chaos;

// Read only game-owned in-memory values. A client changing profiles or a
// missing local cache never inherits a previous player's rank.
internal sealed class NativeProgress{
    internal const string Bucket="faction_6";
    readonly RankBook book;
    nint manager;
    bool approved,firstUse;
    // A cache refill can temporarily omit an earned entry. Remember only
    // whether this owner has proven positive XP until the plugin unloads.
    readonly HashSet<string> played=new(StringComparer.Ordinal);
    string admittedOwner;
    internal string Account=>admittedOwner;
    internal bool CurrentOwner(){
        var source=Current();
        if(source==null||source.Pointer!=manager||!approved||string.IsNullOrWhiteSpace(admittedOwner))return false;
        return source.TryCast<Assets.Code.UserProfile.UserProfileManager>()?._kaosManager?.UserId==admittedOwner;
    }
    internal bool FirstUse=>firstUse&&admittedOwner!=null;
    internal NativeProgress(RankBook book){this.book=book;}
    internal void Clear(){manager=0;approved=false;admittedOwner=null;firstUse=false;}
    static Profile Current(){
        var setup=ServiceLocator.GetService<Setup>();
        return setup?._userProfileManager??setup?.CurrentSetup?.UserProfileManager;
    }
    static bool Local(Profile source,out LocalProfile local){
        local=null;
        var kaos=source?.TryCast<Assets.Code.UserProfile.UserProfileManager>()?._kaosManager;
        var cache=kaos?.UserProfile?._userprofileCache;
        var id=kaos?.UserId;
        return cache!=null&&cache._localUserProfileValid&&cache._profileCache!=null&&
            !string.IsNullOrWhiteSpace(id)&&cache._profileCache.TryGetValue(id,out local)&&
            local!=null&&local.UserId==id;
    }
    // The native result event can invalidate the cache before dispatch.
    // Validate its immutable input against the current local service identity.
    internal bool Before(LocalProfile witness,out int before){
        before=-1;
        var kaos=Current()?.TryCast<Assets.Code.UserProfile.UserProfileManager>()?._kaosManager;
        var id=kaos?.UserId;
        if(string.IsNullOrWhiteSpace(id)||id!=admittedOwner||witness==null||witness.UserId!=id)return false;
        var xp=witness.Experiences;
        if(xp==null)return false;
        if(xp.TryGetValue(Bucket,out int points)){
            if(points<0)return false;
            before=points;
            return true;
        }
        // Only accept a missing pre-award entry when the verified opening
        // read observed a first use by the same owner. The native grant and
        // old/new values still have to reconcile at the current result.
        if(!firstUse||xp.TryGetValue("faction_chaos",out _))return false;
        before=0;
        return true;
    }
    bool Thresholds(Profile source){
        for(int i=1;i<=RankBook.Last;i++){
            var row=book.At(i);
            if(source.GetFactionLevelForXP(row.XP)!=row.NativeLabel||
                i>1&&source.GetFactionLevelForXP(row.XP-1)!=book.At(i-1).NativeLabel)return false;
        }
        return true;
    }
    internal LevelRead Read(Profile candidate=null){
        firstUse=false;admittedOwner=null;
        var source=Current()??candidate;
        if(source==null||source.Pointer==IntPtr.Zero||candidate!=null&&source.Pointer!=candidate.Pointer)return default;
        if(manager!=source.Pointer){
            Clear();
            approved=Thresholds(source);
            if(approved)manager=source.Pointer;
        }
        if(!approved||!Local(source,out var local))return default;
        var xp=local.Experiences;
        if(xp==null)return default;
        // Unplayed factions may be absent from a complete local cache.
        // A missing or invalid cache, an alternate bucket or a mismatched
        // identity is never evidence of zero earned XP.
        bool missing=!xp.TryGetValue(Bucket,out int points);
        if(missing){
            if(xp.TryGetValue("faction_chaos",out _))return default;
            points=0;
        }
        if(points<0||points==0&&played.Contains(local.UserId))return default;
        var result=LevelRead.FromExperience(book,points);
        if(!result.Valid||source.GetFactionLevelForXP(points)!=book.At(result.Rank).NativeLabel||
           !(Math.Abs(source.GetNormalizedLevelProgressForXP(points)-result.Fraction)<.0001f))return default;
        if(points>0)played.Add(local.UserId);
        firstUse=missing;admittedOwner=local.UserId;
        return result;
    }
}
