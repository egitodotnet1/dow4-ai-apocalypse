// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Numerics;
namespace Demeisen.Chaos;
internal sealed class Recipe {
    public string Key,MeshDigest,PoseDigest;
    public int Slots,Bones;
    public float Stride,MirrorScale;
    public int Pivot;
    public byte[] Mask;
    public Vector3 Min,Max;
    public readonly HashSet<string> Units=new(StringComparer.Ordinal);
    public string PathOf(string dir,string ext)=>Path.Combine(dir,"Bodies",Key+ext);
    public static string Digest(string path){
        using var fs=File.OpenRead(path);using var sha=SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(fs));
    }
    public void Verify(string dir){
        if(!string.Equals(MeshDigest,Digest(PathOf(dir,".mkskin")),StringComparison.OrdinalIgnoreCase)||
           !string.Equals(PoseDigest,Digest(PathOf(dir,".pose")),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Wrong files for {Key}");
    }
}
internal static class Catalog {
    public static Dictionary<string,Recipe> Read(string dir,string pack){
        var result=new Dictionary<string,Recipe>(StringComparer.Ordinal);
        using var f=File.OpenRead(Path.Combine(dir,"Bodies.bin"));
        using var r=new BinaryReader(f,Encoding.UTF8,true);
        if(!r.ReadBytes(8).AsSpan().SequenceEqual(Encoding.ASCII.GetBytes("AIAcrew4"))) throw new InvalidDataException("catalog");
        if(!string.Equals(r.ReadString(),Recipe.Digest(Path.Combine(pack,"aia-chaos.modkit.json")),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Chaos pack and body catalog versions differ");
        if(!string.Equals(r.ReadString(),Recipe.Digest(Path.Combine(pack,"aia-research-costs.json")),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Chaos research and body catalog versions differ");
        int n=r.ReadInt32();if(n<1||n>256)throw new InvalidDataException("catalog count");
        for(int i=0;i<n;i++){
            var d=new Recipe{Key=r.ReadString(),MeshDigest=r.ReadString(),PoseDigest=r.ReadString(),Slots=r.ReadInt32(),Bones=r.ReadInt32(),Stride=r.ReadSingle(),MirrorScale=r.ReadSingle(),
                Min=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle()),Max=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle())};
            if(d.Key.Length is <1 or >64||d.Bones is <1 or >512||d.Slots is <1 or >256||d.MeshDigest.Length!=64||d.PoseDigest.Length!=64||
               !(d.MirrorScale>=0&&d.MirrorScale<=4&&d.Stride>=0&&d.Stride<=100&&d.Min.Length()<200&&d.Max.Length()<200&&
                 d.Min.X<d.Max.X&&d.Min.Y<d.Max.Y&&d.Min.Z<d.Max.Z))throw new InvalidDataException("bad dimensions");
            foreach(char c in d.Key)if(!(c>='a'&&c<='z'||c>='0'&&c<='9'||c=='_'))throw new InvalidDataException("bad body name");
            int uses=r.ReadInt32();if(uses<1||uses>128)throw new InvalidDataException("unit count");
            d.Pivot=r.ReadInt32();
            int mask=r.ReadInt32();
            if(mask!=(d.Stride>0?d.Bones:0)||d.Pivot< -1||d.Pivot>=mask)throw new InvalidDataException("upper layout");
            d.Mask=r.ReadBytes(mask);
            if(d.Mask.Length!=mask||Array.Exists(d.Mask,b=>b>2)||mask>0&&
                (Array.IndexOf(d.Mask,(byte)0)<0||Array.IndexOf(d.Mask,(byte)2)<0||d.Pivot>=0&&d.Mask[d.Pivot]!=2))
                throw new InvalidDataException("upper mask");
            for(int j=0;j<uses;j++){
                var unit=r.ReadString();
                if(!unit.StartsWith("unit_cha_",StringComparison.Ordinal)&&!unit.StartsWith("unit_dae_",StringComparison.Ordinal))
                    throw new InvalidDataException("non-Chaos binding");
                d.Units.Add(unit);result.Add(unit,d);
            }
        }
        if(f.Position!=f.Length)throw new InvalidDataException("extra catalog bytes");
        return result;
    }
}
