// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Demeisen.Chaos.Sound;

// The transferred engine retains its original identity. Its speech belongs
// to the installed Imperial bank. Never admit a faction by name prefix.
internal static class BanelordVoice {
    internal const string Unit="unit_am_titan_banelord";
    const string Sheet="512cd91318887653592e96c9108accb67e7eb7aa3689a8b9eda0fdfe9ab3da5b";
    const long Bytes=359795488;
    static readonly (string Name,int Count)[] Groups={
        ("selection",4),("move",4),("attack",4),("idle_generic",2),("morale",2),("morale_restored",4)
    };
    internal sealed record Sample(string Hash,long Offset,int Frames,int Channels,int Rate,string File);
    internal static bool Owns(string key,bool admitted)=>key!=null&&(
        key.StartsWith("unit_cha_",StringComparison.Ordinal)||key.StartsWith("unit_dae_",StringComparison.Ordinal)||
        (admitted&&key==Unit));
    internal static string Role(string actor,string call,string name){
        var original=Policy.Role(call,name);
        if(actor==Unit&&original==""&&call=="NoCall"&&!string.IsNullOrEmpty(name)&&
            (name.Equals("idle_generic",StringComparison.OrdinalIgnoreCase)||
             name.EndsWith("_idle_generic",StringComparison.OrdinalIgnoreCase))&&
            !name.Contains("declin",StringComparison.OrdinalIgnoreCase)&&
            !name.Contains("invalid",StringComparison.OrdinalIgnoreCase)&&
            !name.Contains("deselect",StringComparison.OrdinalIgnoreCase))return "idle_generic";
        return original;
    }
    static bool Named(DirectoryInfo d,string name)=>d!=null&&d.Exists&&
        string.Equals(d.Name,name,StringComparison.OrdinalIgnoreCase)&&
        (d.Attributes&FileAttributes.ReparsePoint)==0;
    static bool Plain(FileInfo f)=>f.Exists&&(f.Attributes&FileAttributes.ReparsePoint)==0;
    // Only after WinScope has admitted this private player's root. The
    // exact table is small. Verify PCM by line lazily, as on Chaos units.
    internal static bool Add(string dir,Dictionary<string,List<Sample>> all){
        if(string.IsNullOrEmpty(dir)||!Path.IsPathFullyQualified(dir))return false;
        var local=new DirectoryInfo(dir);
        if(!Named(local,"Audio")||!Named(local.Parent,"AIA.Chaos")||!Named(local.Parent.Parent,"plugins")||
           !Named(local.Parent.Parent.Parent,"BepInEx"))return false;
        var bank=new DirectoryInfo(Path.Combine(local.Parent.Parent.Parent.FullName,"aiaguardaudio"));
        if(!Named(bank,"aiaguardaudio"))return false;
        var index=new FileInfo(Path.Combine(bank.FullName,"events.tsv"));
        var pcm=new FileInfo(Path.Combine(bank.FullName,"guard.pcm"));
        if(!Plain(index)||index.Length!=1104061||!Plain(pcm)||pcm.Length!=Bytes)return false;
        var bytes=File.ReadAllBytes(index.FullName);
        if(!Convert.ToHexString(SHA256.HashData(bytes)).Equals(Sheet,StringComparison.OrdinalIgnoreCase))return false;
        var pending=new Dictionary<string,List<Sample>>(StringComparer.Ordinal);
        foreach(var (key,_) in Groups){
            if(all.ContainsKey(Unit+"/"+key))return false;
            pending.Add(key,new());
        }
        using var table=new StreamReader(new MemoryStream(bytes,false),Encoding.UTF8);
        for(string line=table.ReadLine();line!=null;line=table.ReadLine()){
            if(!line.StartsWith(Unit+"\t",StringComparison.Ordinal))continue;
            var q=line.Split('\t');
            if(q.Length!=7||!pending.TryGetValue(q[1],out var group))return false;
            var clip=new Sample(q[2],long.Parse(q[3]),int.Parse(q[4]),int.Parse(q[5]),int.Parse(q[6]),pcm.FullName);
            if(clip.Rate!=44100||clip.Channels<1||clip.Channels>2||clip.Frames<1||clip.Frames>44100*60||
               clip.Offset<0||clip.Offset>Bytes-2L*clip.Frames*clip.Channels||group.Contains(clip))return false;
            group.Add(clip);
        }
        foreach(var (key,count) in Groups)if(pending[key].Count!=count)return false;
        foreach(var (key,_) in Groups)all.Add(Unit+"/"+key,pending[key]);
        return true;
    }
    internal static byte[] Read(Sample s){
        int bytes=checked(2*s.Frames*s.Channels);
        byte[] data=new byte[bytes];
        using(var file=File.OpenRead(s.File)){
            file.Position=s.Offset;
            for(int i=0;i<data.Length;){
                int count=file.Read(data,i,data.Length-i);
                if(count==0)throw new EndOfStreamException();
                i+=count;
            }
        }
        if(!string.Equals(Convert.ToHexString(SHA256.HashData(data)),s.Hash,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("PCM hash");
        return data;
    }
}
