// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace NorthVandea;

// Read an AIAO group at a time. The source file is never retained in full.
// Key__sector names share one palette and differ only in culling bounds.
internal static class DriftStream {
    internal readonly record struct Part(string Id,string Palette,float[] Data,int[] Indices){
        internal int VertexCount=>Data.Length/8;
    }
    internal readonly record struct Total(int Groups,int Materials,int Vertices,int Faces);
    static void Need(bool ok,string key){
        if(!ok)throw new InvalidDataException("North Vandea objects • "+key);
    }
    static void ReadFull(Stream stream,Span<byte> dst){
        while(!dst.IsEmpty){
            int n=stream.Read(dst);
            if(n==0)throw new EndOfStreamException();
            dst=dst[n..];
        }
    }
    internal static Total Load(Stream source,Action<Part> capture) {
        Need(source.CanRead&&source.CanSeek&&source.Position==0&&source.Length<=192L*1024*1024,"stream");
        using var r=new BinaryReader(source,Encoding.ASCII,true);
        Need(r.ReadUInt32()==0x4f414941U,"header");
        int count=r.ReadInt32();
        Need(count>=20&&count<=1024,"group count");
        int points=0,faces=0;
        var keys=new HashSet<string>(StringComparer.Ordinal);
        var materials=new HashSet<string>(StringComparer.Ordinal);
        for(int group=0;group<count;group++){
            int length=r.ReadInt32();
            Need(length>=4&&length<=72,"name size");
            var token=r.ReadBytes(length);
            string name=Encoding.ASCII.GetString(token);
            Need(token.Length==length&&name.StartsWith("nv_",StringComparison.Ordinal)&&
                 name.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_')&&keys.Add(name),"name");
            int end=name.IndexOf("__",StringComparison.Ordinal);
            string key=end<0?name:name[..end];
            materials.Add(key);
            Need(materials.Count<=96,"palettes");
            int nv=r.ReadInt32(),ni=r.ReadInt32();
            Need(nv>=3&&nv<=850000&&ni>=3&&ni<=3600000&&ni%3==0,"mesh size");
            points+=nv;faces+=ni/3;
            Need(points<=4400000&&faces<=3500000&&source.Length-source.Position>=32L*nv+4L*ni,"mesh budget");
            var data=new float[nv*8];
            var indices=new int[ni];
            ReadFull(source,MemoryMarshal.AsBytes<float>(data));
            ReadFull(source,MemoryMarshal.AsBytes<int>(indices));
            for(int i=0;i<indices.Length;i++)
                if((uint)indices[i]>=(uint)nv)throw new InvalidDataException("Vertex address "+name);
            for(int i=0;i<data.Length;i++)
                if(!float.IsFinite(data[i])||Math.Abs(data[i])>33000)throw new InvalidDataException("Geometry "+name);
            capture(new Part(name,key,data,indices));
        }
        Need(source.Position==source.Length&&keys.Contains("nv_gate_s")&&keys.Contains("nv_gate_w"),"gates or trailer");
        return new Total(count,materials.Count,points,faces);
    }
}
