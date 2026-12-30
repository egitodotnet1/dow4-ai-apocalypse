using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace Princeps.Transit;

internal sealed class TransportData
{
    internal sealed record Coat(int Size,int Height,byte[] Rgba);
    internal sealed record SpanGroup(int Group,int Finish,float[] Vertices,int[] Faces);
    internal readonly float[] Ramp;
    internal readonly Coat[] Paint=new Coat[9];
    internal readonly SpanGroup[] Skin;
    internal int Faces {get;}

    static T[] Read<T>(BinaryReader r,int n) where T:unmanaged
    {
        T[] payload=new T[n];
        Span<byte> bytes=MemoryMarshal.AsBytes(payload.AsSpan());
        while(!bytes.IsEmpty)
        {
            int k=r.Read(bytes);
            if(k<1)throw new EndOfStreamException();
            bytes=bytes[k..];
        }
        return payload;
    }

    internal TransportData(Stream src)
    {
        using var zip=new ZLibStream(src,CompressionMode.Decompress);
        using var r=new BinaryReader(zip);
        if(Encoding.ASCII.GetString(r.ReadBytes(8))!="F30LIFT1")throw new InvalidDataException("Airframe version");
        int skins=r.ReadInt32(),groups=r.ReadInt32(),frames=r.ReadInt32();
        if(skins!=7||groups<16||groups>64||frames!=33)throw new InvalidDataException("Airframe counts");
        Ramp=Read<float>(r,frames);
        for(int i=0;i<skins;i++)
        {
            int k=r.ReadInt32(),w=r.ReadInt32(),h=r.ReadInt32();
            if(k<1||k>8||k==6||Paint[k]!=null||w<16||w>4096||h<16||h>4096)
                throw new InvalidDataException("Paint size");
            Paint[k]=new(w,h,Read<byte>(r,4*w*h));
        }
        Skin=new SpanGroup[groups];
        for(int i=0;i<groups;i++)
        {
            int slot=r.ReadInt32(),key=r.ReadInt32(),n=r.ReadInt32(),m=r.ReadInt32();
            if(slot<0||slot>16||key<0||key>8||n<3||n>400000||m<3||m>1500000||m%3!=0)
                throw new InvalidDataException("Section dimensions");
            var vertices=Read<float>(r,8*n);
            var faces=Read<int>(r,m);
            foreach(float x in vertices)if(!float.IsFinite(x))throw new InvalidDataException("Vertex");
            foreach(int f in faces)if(f<0||f>=n)throw new InvalidDataException("Index");
            Skin[i]=new(slot,key,vertices,faces);
            Faces+=m/3;
        }
        if(zip.ReadByte()!=-1)throw new InvalidDataException("Unexpected trailing data");
    }
}
