// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.Text;
using System.IO;
using System.Security.Cryptography;

namespace NorthVandea;

// Private, optional BC7 source. There is one current map, one stream and no global loader.
// Only the named sheet is read. All offsets are constructed from checked packet lengths.
internal sealed class ColourBank:IDisposable {
    internal readonly record struct Sheet(int W,int H,long At,int Bytes,byte[] Digest);
    internal readonly Dictionary<string,Sheet> Contents=new(StringComparer.Ordinal);
    readonly BinaryReader source;
    internal int Used {get;private set;}
    internal static int Chain(int w,int h){
        if(w<4||h<4||w>2048||h>2048||(w&(w-1))!=0||(h&(h-1))!=0)
            throw new InvalidDataException("Winter page dimensions");
        int bytes=0;
        while(true){
            bytes+=Math.Max(4,w)*Math.Max(4,h);
            if(w+h==2)return bytes;
            w=Math.Max(1,w/2);
            h=Math.Max(1,h/2);
        }
    }
    internal ColourBank(Stream file) {
        source=new BinaryReader(file,Encoding.ASCII,false);
        try{
            if(!file.CanRead||!file.CanSeek||file.Position!=0||file.Length<128||file.Length>80*1024*1024||
               Encoding.ASCII.GetString(source.ReadBytes(8))!="VANDEAC7")throw new InvalidDataException("Winter page stream");
            int n=source.ReadInt32();
            if(n<1||n>48)throw new InvalidDataException("Winter page count");
            for(int i=0;i<n;i++){
                int len=source.ReadInt32();
                if(len<4||len>72)throw new InvalidDataException("Winter page name");
                var key=Encoding.ASCII.GetString(source.ReadBytes(len));
                if(!key.StartsWith("nv_",StringComparison.Ordinal)||key.Length!=len)
                    throw new InvalidDataException("Unknown winter page");
                foreach(char c in key)
                    if(c!='_'&&!(c>='a'&&c<='z')&&!(c>='0'&&c<='9'))throw new InvalidDataException("Winter page character");
                int w=source.ReadInt32(),h=source.ReadInt32(),bytes=source.ReadInt32();
                byte[] hash=source.ReadBytes(32);
                if(hash.Length!=32||bytes!=Chain(w,h)||bytes>file.Length-file.Position||
                   !Contents.TryAdd(key,new Sheet(w,h,file.Position,bytes,hash)))throw new InvalidDataException("Winter page entry "+key);
                file.Position+=bytes;
            }
            if(file.Position!=file.Length)throw new InvalidDataException("Winter page trailer");
        }catch{source.Dispose();throw;}
    }
    internal byte[] Read(string key,out int width,out int height) {
        width=height=0;
        if(!Contents.TryGetValue(key,out Sheet item))return null;
        source.BaseStream.Position=item.At;
        byte[] image=source.ReadBytes(item.Bytes);
        if(image.Length!=item.Bytes || !SHA256.HashData(image).AsSpan().SequenceEqual(item.Digest))
            throw new InvalidDataException("Wrong BC7 payload "+key);
        width=item.W;height=item.H;
        return image;
    }
    internal void Uploaded()=>Used++;
    public void Dispose()=>source.Dispose();
}
