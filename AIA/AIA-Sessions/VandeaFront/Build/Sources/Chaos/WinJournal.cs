// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Text.Json;
using System.Collections.Generic;
using System.Linq;
namespace Demeisen.Chaos;

// Each unmodified owner record is at most 126 awards. Keep the entire
// history so an old result can never displace a newer one on restart.
internal sealed record WinEntry(string Match,int PreviousXp,int CurrentXp,int Points);
internal sealed record WinHistory(int Version,string Owner,int SeedXp,WinEntry[] Entries);
internal sealed record WinFile(WinHistory Data,string Digest);
internal readonly record struct WinBalance(int SeedXp,int Earned,int Awards,WinScore Score){
    internal bool Valid=>Score.Valid;
}
internal readonly record struct Settlement(WinBalance Balance,int Granted,string Reason);

internal sealed class WinJournal {
    readonly WinTrack track;
    readonly string root,owner,main,backup;
    const int Limit=65536;
    internal WinJournal(WinTrack data,string folder,string key){
        if(data==null||string.IsNullOrEmpty(folder)||!Path.IsPathFullyQualified(folder)||!WinKeys.Valid(key))
            throw new ArgumentException("invalid local progress location");
        track=data;root=Path.GetFullPath(folder);owner=key;
        main=Path.Combine(root,key+".json");
        backup=main+".bak";
    }
    static void Require(bool ok,string why){if(!ok)throw new InvalidDataException(why);}
    static void Regular(string path){
        try{
            var flags=File.GetAttributes(path);
            Require((flags&(FileAttributes.ReparsePoint|FileAttributes.Directory))==0,"unexpected ledger path");
        }catch(FileNotFoundException){}
        catch(DirectoryNotFoundException){}
    }
    void DirectoryCheck(){
        for(var folder=new DirectoryInfo(root);folder!=null;folder=folder.Parent)
            if(folder.Exists)Require((folder.Attributes&FileAttributes.ReparsePoint)==0,"redirected progress folder");
    }
    WinBalance Balance(WinHistory data){
        Require(data!=null&&data.Version==1&&data.Owner==owner&&data.SeedXp>=0&&
                data.Entries!=null&&data.Entries.Length<=WinTrack.Cap,"invalid progress header");
        var matches=new HashSet<string>(StringComparer.Ordinal);
        int high=data.SeedXp;
        int points=0;
        var current=track.Resolve(data.SeedXp,0);
        foreach(var item in data.Entries){
            Require(!current.Complete&&item!=null&&item.Points is 1 or 3&&
                WinKeys.Valid(item.Match)&&matches.Add(item.Match)&&
                item.PreviousXp>=high&&item.CurrentXp>=item.PreviousXp,"invalid result history");
            high=item.CurrentXp;
            points+=item.Points;
            current=track.Resolve(data.SeedXp,points);
        }
        Require(current.Valid,"invalid progress amount");
        return new(data.SeedXp,points,data.Entries.Length,current);
    }
    static string Checksum(WinHistory data)=>WinKeys.Hash(JsonSerializer.Serialize(data));
    WinHistory ReadFile(string path,out bool corrupt){
        Regular(path);corrupt=false;
        try{
            using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            Require(file.Length is >0 and <=Limit,"unexpected ledger length");
            var doc=JsonSerializer.Deserialize<WinFile>(file);
            Require(doc!=null&&doc.Data!=null&&doc.Digest==Checksum(doc.Data),"damaged ledger");
            Balance(doc.Data);
            return doc.Data;
        }catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
        catch(Exception ex)when(ex is JsonException or InvalidDataException){
            corrupt=true;return null;
        }
    }
    WinHistory Read(int currentXp,out bool repair){
        if(currentXp<0)throw new ArgumentOutOfRangeException(nameof(currentXp));
        DirectoryCheck();
        var a=ReadFile(main,out bool badA);
        var b=ReadFile(backup,out bool badB);
        repair=false;
        if(a==null&&b==null){
            Require(!badA&&!badB,"both progress copies unavailable");
            return new WinHistory(1,owner,currentXp,Array.Empty<WinEntry>());
        }
        if(a==null||b==null){repair=true;return a??b;}
        if(b.Entries.Length>a.Entries.Length)(a,b)=(b,a);
        Require(a.SeedXp==b.SeedXp&&a.Entries.Take(b.Entries.Length).SequenceEqual(b.Entries),"divergent copies");
        repair=a.Entries.Length!=b.Entries.Length;
        return a;
    }
    internal WinBalance Preview(int currentXp)=>Balance(Read(currentXp,out _));

    static void StoreFile(string path,byte[] payload){
        Regular(path);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".new";
        bool created=false;
        try{
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough)){
                created=true;
                f.Write(payload,0,payload.Length);
                f.Flush(true);
            }
            if(File.Exists(path))File.Replace(temp,path,null);
            else File.Move(temp,path);
            created=false;
        }finally{
            if(created)File.Delete(temp);
        }
    }
    void Persist(WinHistory state){
        Balance(state);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new WinFile(state,Checksum(state)));
        Require(bytes.Length<Limit,"oversize ledger");
        StoreFile(main,bytes);
        StoreFile(backup,bytes);
        Require(File.ReadAllBytes(main).SequenceEqual(bytes)&&File.ReadAllBytes(backup).SequenceEqual(bytes),"journal verification");
    }
    internal Settlement Commit(string key,LocalOutcome result){
        int amount=result.Points;
        if(amount<=0||!WinKeys.Valid(key))return new(default,0,"ineligible");
        DirectoryCheck();
        Directory.CreateDirectory(root);
        DirectoryCheck();
        string mutex=main+".lock";
        Regular(mutex);
        using var lease=new FileStream(mutex,FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
        var state=Read(result.PreviousXp,out bool repair);
        var prior=Balance(state);
        // Separate genuine matches may both award zero native XP.
        bool duplicate=state.Entries.Any(e=>e.Match==key||e.PreviousXp==result.PreviousXp&&
            e.CurrentXp==result.CurrentXp&&e.CurrentXp!=e.PreviousXp);
        int high=state.Entries.Length==0?state.SeedXp:state.Entries[^1].CurrentXp;
        if(duplicate||result.PreviousXp<high){
            if(repair)Persist(state);
            return new(prior,0,duplicate?"duplicate":"stale");
        }
        if(prior.Score.Complete){
            if(repair||prior.Awards==0)Persist(state);
            return new(prior,0,"cap");
        }
        var next=state with{Entries=state.Entries.Append(new WinEntry(key,result.PreviousXp,result.CurrentXp,amount)).ToArray()};
        Persist(next);
        return new(Balance(next),amount,"awarded");
    }
}
