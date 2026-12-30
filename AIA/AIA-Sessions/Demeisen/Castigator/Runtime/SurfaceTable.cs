// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Text.Json;
using System.Collections.Generic;

namespace Demeisen.F30.Rig;

internal static class Files
{
    internal static string Inside(string folder, string file)
    {
        Validate.Require(!String.IsNullOrEmpty(file) && file.Length<=100 && file==Path.GetFileName(file)
            && file.IndexOfAny(Path.GetInvalidFileNameChars())<0 && file!="." && file!="..","Unexpected file");
        string path=Path.Combine(folder,file);
        var attr=File.GetAttributes(path);
        Validate.Require((attr & (FileAttributes.Directory|FileAttributes.ReparsePoint))==0,"Expected regular file");
        return path;
    }

    internal static string Text(JsonElement row,string key)
    {
        var value=row.GetProperty(key).GetString();
        Validate.Require(value is {Length:>0 and <=160},"Text "+key);
        return value;
    }

    internal static string Hash(JsonElement row,string key)
    {
        var digest=Text(row,key);
        Validate.Require(digest.Length==64 && Convert.FromHexString(digest).Length==32,"Digest");
        return digest;
    }

    internal static int Number(JsonElement row,string key,int low,int high)
    {
        int v=row.GetProperty(key).GetInt32();
        Validate.Require(v>=low && v<=high,"Numeric field "+key);
        return v;
    }

    internal static float[] Array(JsonElement row,string key,int size,float high)
    {
        var a=row.GetProperty(key);
        Validate.Require(a.GetArrayLength()==size,"Array size "+key);
        float[] values=new float[size];
        for (int i=0; i<size; ++i)
        {
            float v=a[i].GetSingle();
            Validate.Require(v>=0 && v<=high,"Array field "+key);
            values[i]=v;
        }
        return values;
    }

    internal static JsonDocument Read(string folder,string file,string pin)
        => JsonDocument.Parse(Skins.ReadFile(Inside(folder,file),pin,16,4*1024*1024));
}

internal sealed class Sheet
{
    internal readonly string Path,Hash,Name;
    internal readonly int Width,Length;
    internal readonly bool Base;

    internal Sheet(string root,JsonElement item,int id)
    {
        string[] kind={"Base","Mask","Normal"};
        Base=id%3==0;
        Name=Files.Text(item,"name");
        Validate.Require(Files.Number(item,"index",0,23)==id && Files.Text(item,"role")==kind[id%3]
            && Files.Text(item,"transfer")== (Base?"sRGB":"linear"),"Wrong transfer");
        Hash=Files.Hash(item,"sha");
        string original=Files.Hash(item,"source");
        string file=Files.Text(item,"file");
        Path=Files.Inside(root,file);
        Width=Files.Number(item,"width",512,8192);
        Validate.Require(Width==Files.Number(item,"height",512,8192) && (Width & (Width-1))==0,
            "Unexpected atlas");
        Length=Files.Number(item,"bytes",1,70_000_000);
        Validate.Require(new FileInfo(Path).Length==Length,"Map size");
        if (Base) Validate.Require(Hash==original && (file.EndsWith(".png") || file.EndsWith(".jpg")),"Repaint");
        else Validate.Require(Length==Width*Width*4 && file.EndsWith(".rgba"),"Raw mask");
    }

    internal byte[] Bytes() => Skins.ReadFile(Path,Hash,Length,Length);
}

internal sealed class Finish
{
    internal readonly string Name;
    internal readonly bool TwoSided;
    internal readonly float[] Base,Glow;
    internal readonly float Metallic,Roughness;
    internal readonly int Map;

    internal Finish(JsonElement value)
    {
        Name=Files.Text(value,"name");
        TwoSided=value.GetProperty("double").GetBoolean();
        Base=Files.Array(value,"base",4,1);
        Glow=Files.Array(value,"emissive",3,16);
        Metallic=value.GetProperty("metallic").GetSingle();
        Roughness=value.GetProperty("roughness").GetSingle();
        Map=Files.Number(value,"map",-1,21);
        Validate.Require(Base[3]==1 && (Map<0 || Map%3==0) && Metallic>=0 && Metallic<=1
            && Roughness>=0 && Roughness<=1,"Role");
        var m=Files.Array(value,"metalRemap",2,1);
        var s=Files.Array(value,"smoothRemap",2,1);
        Validate.Require(m[0]==0 && m[1]==Metallic && s[1]==1 &&
            MathF.Abs(s[0]+Roughness-1)<1e-6f,"Remap");
    }
}

internal sealed class SurfaceTable
{
    internal readonly Sheet[] Sheets=new Sheet[24];
    internal readonly Finish[] Finishes;
    internal readonly int[][] Levels=new int[3][];
    internal readonly string[] Sources=new string[3];

    internal SurfaceTable(string root,string digest)
    {
        using var doc=Files.Read(root,"Finishes.json",digest);
        var index=doc.RootElement;
        Validate.Require(Files.Number(index,"version",1,1)==1 &&
            Files.Hash(index,"palette")==Machine.Palette,"Table version");
        var sheets=index.GetProperty("textures");
        var levels=index.GetProperty("levels");
        var inputs=index.GetProperty("shells");
        var coatings=index.GetProperty("materials");
        Validate.Require(sheets.GetArrayLength()==24 && levels.GetArrayLength()==3 &&
            inputs.GetArrayLength()==3 && coatings.GetArrayLength() is >=65 and <=194,"Atlas layout");
        var unique=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<24;++i)
        {
            Sheets[i]=new Sheet(root,sheets[i],i);
            Validate.Require(unique.Add(Sheets[i].Path),"Duplicate atlas");
        }
        Finishes=new Finish[coatings.GetArrayLength()];
        for(int i=0;i<Finishes.Length;++i) Finishes[i]=new Finish(coatings[i]);
        var used=new HashSet<int>();
        for(int level=0;level<3;++level)
        {
            Sources[level]=inputs[level].GetString();
            int n=levels[level].GetArrayLength();
            Validate.Require(n==(level==2?64:65),"Finish count");
            Levels[level]=new int[n];
            var names=new HashSet<string>(StringComparer.Ordinal);
            for(int i=0;i<n;++i)
            {
                int k=Levels[level][i]=levels[level][i].GetInt32();
                Validate.Require((uint)k<Finishes.Length && names.Add(Finishes[k].Name),"Unresolved finish");
                used.Add(k);
            }
        }
        Validate.Require(used.Count==Finishes.Length,"Unused finish");
    }
}
