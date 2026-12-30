// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Row=Demeisen.Chaos.Sound.BanelordVoice.Sample;

namespace Demeisen.Chaos.Sound;
// Supplied unit voices. Called inside Audio.Load for the Legion player root only.
// No global shouts, new AudioSource, volume multiplier or faction aliases.
internal static partial class LegionCalls {
    const string Tag="@legion/";
    const string Prefix="shouts_csm_";
    const string Blade="unit_cha_rise_butcher";
    static bool Ordinary(FileSystemInfo x)=>x!=null&&x.Exists&&(x.Attributes&FileAttributes.ReparsePoint)==0;
    static bool Folder(DirectoryInfo x,string name)=>Ordinary(x)&&x.Name.Equals(name,StringComparison.OrdinalIgnoreCase);
    static void Check(bool v,string reason){if(!v)throw new InvalidDataException("Legion response "+reason);}
    internal static bool Add(string dir,Dictionary<string,List<Row>> all) {
        if(string.IsNullOrEmpty(dir)||!Path.IsPathFullyQualified(dir))return false;
        var audio=new DirectoryInfo(dir);
        if(!Folder(audio,"Audio")||!Folder(audio.Parent,"AIA.Chaos")||!Folder(audio.Parent.Parent,"plugins")||
           !Folder(audio.Parent.Parent.Parent,"BepInEx"))return false;
        var parent=new DirectoryInfo(Path.Combine(audio.Parent.FullName,"Legion"));
        if(!Folder(parent,"Legion"))return false;
        var sheet=new FileInfo(Path.Combine(parent.FullName,"Responses.bin"));
        var pcm=new FileInfo(Path.Combine(parent.FullName,"Responses.pcm"));
        if(!Ordinary(sheet)||!Ordinary(pcm)||sheet.Length<20||sheet.Length>512*1024||pcm.Length!=Size)return false;
        var bytes=File.ReadAllBytes(sheet.FullName);
        if(Convert.ToHexString(SHA256.HashData(bytes))!=Receipt)return false;
        using var src=new MemoryStream(bytes,false);
        using var table=new BinaryReader(src,Encoding.UTF8);
        Check(Encoding.ASCII.GetString(table.ReadBytes(8))=="AIAvox01"&&table.ReadInt32()==Size&&
              table.ReadInt32()==Count,"header");
        var clips=new Row[Count];
        int start=0;
        for(int i=0;i<Count;i++){
            string hash=Convert.ToHexString(table.ReadBytes(32)).ToLowerInvariant();
            int offset=table.ReadInt32(),n=table.ReadInt32();
            Check(offset==start&&n>=1&&n<=60*22050&&n*2<=Size-start,"extent");
            start+=n*2;
            clips[i]=new Row(hash,offset,n,1,22050,pcm.FullName);
        }
        var roles=new HashSet<string>(Speakers.Values,StringComparer.Ordinal);
        int types=table.ReadInt32();
        Check(start==Size&&roles.Count==types,"dimensions");
        var pending=new Dictionary<string,List<Row>>(StringComparer.Ordinal);
        int total=0;
        for(int i=0;i<types;i++){
            string role=table.ReadString();
            int count=table.ReadInt32();
            Check(roles.Remove(role)&&count>0&&count<=Events-total,"group");
            total+=count;
            for(int j=0;j<count;j++){
                string token=table.ReadString();
                int n=table.ReadInt32();
                Check(token.Length>=1&&token.Length<=96&&n>=1&&n<=96,"token");
                var sample=new List<Row>(n);
                for(int k=0;k<n;k++){
                    int row=table.ReadInt32();
                    Check(row>=0&&row<clips.Length&&!sample.Contains(clips[row]),"variant");
                    sample.Add(clips[row]);
                }
                foreach(var pair in Speakers)if(pair.Value==role) {
                    string name=pair.Key+"/"+Tag+token;
                    if(all.ContainsKey(name)||!pending.TryAdd(name,sample))return false;
                }
            }
        }
        Check(total==Events&&src.Position==src.Length,"trailer");
        all.EnsureCapacity(checked(all.Count+pending.Count));
        foreach(var pair in pending)all.Add(pair.Key,pair.Value);
        return true;
    }
    // ShoutId is already the event in the native director. Use a small set of
    // explicitly identified alternatives when the event uses the old AIA name.
    // Unrecognised names and all native effects keep their original routing.
    internal static string Pick(string unit,string name,string mapped,Dictionary<string,List<Row>> all) {
        if(unit==null||!Speakers.ContainsKey(unit)||name==null||name.Length>192)return mapped;
        var id=name.ToLowerInvariant();
        if(id.StartsWith(Prefix,StringComparison.Ordinal))id=id.Substring(Prefix.Length);
        if(id.Contains("deselect")||id.Contains("declin")||id.Contains("invalid")||id.Contains("cancel")||
           id.Contains("fail")||id.Contains("preview")||id.Contains("ambient")||id.Contains("loop")||
           id.StartsWith("tls_",StringComparison.Ordinal)||id.StartsWith("sfx_",StringComparison.Ordinal))return "";
        bool blade=unit==Blade;
        if(blade&&id.StartsWith("action_attack_",StringComparison.Ordinal)&&id.Contains("ranged"))return "";
        string stem=unit+"/"+Tag;
        if(id.Length!=0&&all.ContainsKey(stem+id))return Tag+id;
        if(string.IsNullOrEmpty(mapped)||all.ContainsKey(unit+"/"+mapped)||
           !unit.StartsWith("unit_cha_rise_",StringComparison.Ordinal))return mapped;
        string key=mapped switch{
            "unit_complete"=>"notify_spawn",
            "selection"=>"select_ooc",
            "move"=>"action_move_ooc",
            "attack"=>blade?"action_attack_melee":"action_attack_ranged",
            "capture"=>"action_capture_generic",
            "die"=>"guttural_death",
            _=>null
        };
        return key!=null&&all.ContainsKey(stem+key)?Tag+key:mapped;
    }
}
