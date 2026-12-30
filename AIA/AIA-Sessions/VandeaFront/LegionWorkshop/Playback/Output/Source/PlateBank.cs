// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Security.Cryptography;
namespace Demeisen.Chaos;

// Tables are compiled in this profile only. No archive path or input string is
// used to select a file. The decoder is usable without loading Unity.
internal static partial class PlateBank {
    internal sealed record Card(string Actor,string Name,int FallbackSlots,int Side,string Stamp);
    internal static Card For(string key){
        if(key==null||(!key.StartsWith("cr_",StringComparison.Ordinal)&&!key.StartsWith("lw_",StringComparison.Ordinal)))return null;
        if(!Sheet.TryGetValue(key,out var d))throw new InvalidDataException("Unknown Legion body");
        return d;
    }
    internal static int Lease(Recipe d,string actor){
        var page=For(d.Key);
        if(page==null)return d.Slots;
        if(d.Key=="lw_crowned" && page.Actor=="unit_cha_keeper_of_secrets" && d.Slots==1 &&
           d.Units.Count==2 && d.Units.Contains("unit_dae_keeper_of_secrets") &&
           d.Units.Contains(page.Actor) && d.Units.Contains(actor))return page.FallbackSlots;
        if(page.Actor!=actor||d.Slots!=1||!d.Units.Contains(actor)||d.Units.Count!=1)
            throw new InvalidDataException("Unrelated Legion body");
        return page.FallbackSlots;
    }
    internal static bool Portrait(string actor)=>actor!=null&&Portraits.Contains(actor);
    internal static int Length(int n){
        if(n!=1024&&n!=2048)throw new InvalidDataException("Plate size");
        int bytes=0;
        for(;n>=1;n>>=1){int blocks=(n+3)>>2;bytes+=blocks*blocks*16;}
        return bytes;
    }
    internal static void Read(string dir,Card d,Action<int,int,byte[]> own){
        using var f=new FileStream(Path.Combine(dir,"Legion","Metal",d.Name+".bc3"),
            FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan);
        Read(f,d,own);
    }
    internal static void Read(Stream f,Card d,Action<int,int,byte[]> own){
        int bytes=Length(d.Side);
        if(!f.CanSeek||!f.CanRead||f.Position!=0||f.Length!=16L+3*bytes)
            throw new InvalidDataException("Armour extent");
        using(var hash=SHA256.Create()){
            if(!string.Equals(Convert.ToHexString(hash.ComputeHash(f)),d.Stamp,StringComparison.Ordinal))
                throw new InvalidDataException("Armour receipt "+d.Name);
        }
        f.Position=0;
        using var b=new BinaryReader(f,Encoding.ASCII,true);
        if(Encoding.ASCII.GetString(b.ReadBytes(8))!="AIApl8d1"||b.ReadInt32()!=d.Side||b.ReadInt32()!=bytes)
            throw new InvalidDataException("Armour page "+d.Name);
        for(int i=0;i<3;i++){
            var page=b.ReadBytes(bytes);
            if(page.Length!=bytes)throw new EndOfStreamException();
            own(i,d.Side,page);
        }
        if(f.Position!=f.Length)throw new InvalidDataException("More plate data");
    }
}
