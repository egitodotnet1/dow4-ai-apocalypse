// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Numerics;
using static NorthVandea.SnowSector;

namespace NorthVandea;

// Keep the diagonal, order and winding of both original triangles in every cell.
// Existing atlas, positions, normals, shadow boundary and collider remain unchanged.
internal static class PavingPlan {
    internal const int CountKinds=5;
    internal readonly record struct Patch(byte Finish,int[] Triangles);
    internal readonly record struct Mapping(float East,float North,float Metres) {
        internal float Scale=>1f/Metres;
        internal Vector2 Offset=>new(.5f-East*Scale,.5f-North*Scale);
        internal Vector2 Project(Vector3 v)=>new Vector2(v.X,v.Z)*Scale+Offset;
    }
    internal static Mapping Chart(int finish)=>finish switch {
        1=>new(970.02355f,1440.02355f,60),
        2=>new(1016.02355f,1748.02355f,160),
        3=>new(-644.97645f,1167.02355f,160),
        4=>new(396.02355f,387.02355f,160),
        _=>throw new ArgumentOutOfRangeException(nameof(finish))
    };
    internal static byte Finish(float east,float north) {
        for(byte key=2;key<CountKinds;key++){
            var m=Chart(key);
            float dx=east-m.East,dz=north-m.North;
            if(dx*dx+dz*dz<=74*74)return key;
        }
        return (byte)(east>=866&&north>=866&&east<=1894&&north<=1894?1:0);
    }
    internal static Patch[] Divide(Sample[] samples,int[] source,byte[] scratch) {
        if(samples==null||source==null||scratch==null||samples.Length!=SnowSector.Count||
           source.Length!=6*Cells*Cells||scratch.Length!=Cells*Cells)throw new InvalidDataException("Sector footprint");
        Span<int> amounts=stackalloc int[CountKinds];
        amounts.Clear();
        for(int j=0,p=0;j<Cells;j++)for(int k=0;k<Cells;k++,p++){
            var a=samples[j*Side+k].Vertex;
            var b=samples[j*Side+k+Side+1].Vertex;
            byte key=Finish((a.X+b.X)*.5f,(a.Z+b.Z)*.5f);
            scratch[p]=key;
            amounts[key]+=6;
        }
        if(amounts[0]==source.Length)return null;
        int n=0;
        for(int k=0;k<CountKinds;k++)if(amounts[k]!=0)n++;
        var list=new Patch[n];
        Span<int> ids=stackalloc int[CountKinds];
        for(byte k=0,i=0;k<CountKinds;k++){
            int length=amounts[k];
            if(length==0)continue;
            ids[k]=i;
            list[i++]=new Patch(k,n==1?source:new int[length]);
            amounts[k]=0;
        }
        if(n>1)for(int p=0;p<scratch.Length;p++){
            int key=scratch[p];
            Array.Copy(source,p*6,list[ids[key]].Triangles,amounts[key],6);
            amounts[key]+=6;
        }
        return list;
    }
}

// Exactly three linear pages. A failed optional block upload can always retry
// the full uncompressed mip chain. The separate chart pin also covers map revision.
internal static class PavingSet {
    internal readonly record struct Sheet(string Name,int Size,int Length,string Hash,string Block);
    internal static Sheet Grout=>new("Grout",1024,5592404,Setts.Grout,null);
    internal static Sheet Yard=>new("Foundry",1024,5592404,Setts.Foundry,Setts.FoundryBC);
    internal static Sheet Altar=>new("Script",2048,22369620,Setts.Script,Setts.ScriptBC);
    internal static bool Allowed(string entry,string version)=>entry==Survey.Map&&version==Survey.Geometry&&
        string.Equals(Edition.Ground,Setts.Surveyed,StringComparison.OrdinalIgnoreCase)&&
        AlpinePin.Chart==Setts.Contours&&AlpinePin.Mask==Setts.Crust;
    internal static int PackedSize(int side){
        int total=0;
        for(;side>0;side>>=1)total+=Math.Max(16,side*side);
        return total;
    }
    internal static bool Match(Sheet sheet,bool compact,byte[] data){
        if(compact&&string.IsNullOrEmpty(sheet.Block))return false;
        return CliffFace.Equal(data,compact?PackedSize(sheet.Size):sheet.Length,compact?sheet.Block:sheet.Hash);
    }
    internal static byte[] Read(string path,Sheet sheet,bool compact){
        if(compact&&string.IsNullOrEmpty(sheet.Block))throw new InvalidDataException("Unsupported packing");
        string file=sheet.Name+(compact?".bc7":".rgba");
        byte[] page=CliffFace.Bytes(path,file,compact?PackedSize(sheet.Size):sheet.Length);
        if(!Match(sheet,compact,page))throw new InvalidDataException("Unverified North Vandea "+file);
        return page;
    }
}
