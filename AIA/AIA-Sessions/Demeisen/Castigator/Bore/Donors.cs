// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Demeisen.F30.Bore;

// The existing private profile supplies the approved textures. Read just the five layers this
// mechanism uses. No global effect keys, shared objects or settings are registered or rewritten.
internal readonly record struct Sheet(string Name,int Width,int Height,int Blend,byte[] Pixels);

internal static class Donors
{
    internal const string Source="3d6272030f8bfc446744d519eaa2e1b210a352db59545099c2251e922f7ad3ea";
    internal static readonly string[] Requested={"volkFlash","glint","billow","smoke","fireball"};

    static void Require(bool valid,string reason)
    {
        if(!valid)throw new InvalidDataException(reason);
    }

    static void SkipCurve(BinaryReader reader,int width)
    {
        int points=reader.ReadInt32();
        Require(points>=1&&points<=128,"Unexpected curve count");
        long bytes=4L*width*points;
        Require(bytes<=reader.BaseStream.Length-reader.BaseStream.Position,"Truncated curve");
        reader.BaseStream.Seek(bytes,SeekOrigin.Current);
    }

    static void ReadLayer(BinaryReader reader,Dictionary<string,Sheet> chosen)
    {
        var file=reader.BaseStream;
        string name=reader.ReadString();
        float seconds=reader.ReadSingle();
        int blend=reader.ReadInt32(),w=reader.ReadInt32(),h=reader.ReadInt32();
        Require(name.Length<=32&&seconds>0&&seconds<60&&blend>=1&&blend<=2&&
            w>0&&h>0&&w<=2048&&h<=2048,"Invalid material parameters");
        SkipCurve(reader,2);
        SkipCurve(reader,2);
        SkipCurve(reader,5);
        int count=w*h*4;
        Require(file.Length-file.Position>=count,"Truncated sheet");
        if(Array.IndexOf(Requested,name)<0)
        {
            file.Seek(count,SeekOrigin.Current);
            return;
        }
        var data=reader.ReadBytes(count);
        Require(data.Length==count&&chosen.TryAdd(name,new Sheet(name,w,h,blend,data)),"Invalid donor sheet");
    }

    internal static Dictionary<string,Sheet> Open(string path)
    {
        using var data=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        using var sha=SHA256.Create();
        Require(data.Length==13662824 && Convert.ToHexString(sha.ComputeHash(data)).Equals(Source,
            StringComparison.OrdinalIgnoreCase),"Unexpected private effect package");
        data.Position=0;
        using var reader=new BinaryReader(data,Encoding.UTF8,true);
        Require(Encoding.ASCII.GetString(reader.ReadBytes(8))=="AIAwarp2","Unknown effect library");
        int layers=reader.ReadInt32(),links=reader.ReadInt32();
        Require(layers>=Requested.Length&&layers<=64&&links>0&&links<=64,"Package size");
        for(int i=0;i<links;++i)
        {
            string name=reader.ReadString(),key=reader.ReadString();
            Require(name.Length<=32&&Guid.TryParseExact(key,"N",out _),"Malformed base reference");
        }
        var result=new Dictionary<string,Sheet>(StringComparer.Ordinal);
        for(int i=0;i<layers;++i)ReadLayer(reader,result);
        Require(result.Count==Requested.Length&&data.Position==data.Length,"Incomplete selection");
        return result;
    }
}
