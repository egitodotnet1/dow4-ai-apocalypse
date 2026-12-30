using System;
using System.Numerics;
using System.Text;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace Princeps.Sunreach;

// Sequential. A main-thread upload never keeps a second copy of an entire district on the heap.
internal sealed class StreetFile : IDisposable
{
    internal readonly record struct Finish(Vector4 Tint,Vector3 Radiance,float Metal,float Gloss);
    internal readonly record struct Torch(int Zone,Vector3 Place,float Range,Vector3 Color,float Energy);
    [StructLayout(LayoutKind.Sequential,Pack=1)]
    internal struct Point
    {
        internal Vector3 Position,Normal;
        internal Vector2 UV;
    }
    internal sealed record Leaf(int Zone,int Detail,int Slot,int Surface,Point[] Vertices,int[] Indices);
    internal readonly int Size,Zones,Length;
    internal readonly Finish[] Glass;
    internal readonly Torch[] Lights;
    internal int Loaded {get;private set;}
    internal int Sheets {get;private set;}
    internal int Triangles {get;private set;}
    internal bool Ready=>Loaded==Length;
    readonly BinaryReader reader;

    static void Require(bool ok,string what)
    {
        if(!ok)throw new InvalidDataException("F30 street "+what);
    }

    int Number(int low,int high)
    {
        int v=reader.ReadInt32();
        Require(v>=low&&v<=high,"index");
        return v;
    }

    float Scalar(float low=0,float high=1)
    {
        float x=reader.ReadSingle();
        Require(x>=low&&x<=high,"value");
        return x;
    }

    Vector3 Color()=>new(Scalar(0,6),Scalar(0,6),Scalar(0,6));

    T[] Chunk<T>(int n) where T:unmanaged
    {
        T[] list=new T[n];
        var bytes=MemoryMarshal.AsBytes(list.AsSpan());
        while(!bytes.IsEmpty)
        {
            int read=reader.BaseStream.Read(bytes);
            if(read<=0)throw new EndOfStreamException("F30 street data");
            bytes=bytes[read..];
        }
        return list;
    }

    internal StreetFile(Stream source)
    {
        reader=new(new BufferedStream(new ZLibStream(source,CompressionMode.Decompress),262144));
        try
        {
            Require(BitConverter.IsLittleEndian && Marshal.SizeOf<Point>()==32 &&
                    Encoding.ASCII.GetString(reader.ReadBytes(8))=="F30LANE3","format");
            Size=Number(2048,2048);
            Glass=new Finish[Number(1,32)];
            Lights=new Torch[Number(1,1700)];
            Length=Number(1,900);
            Zones=Number(1,160);
        }
        catch {reader.Dispose();throw;}
    }

    readonly byte[] skip=new byte[131072];
    internal void SkipLegacySheet()
    {
        Require(Sheets<4,"page order");
        int remaining=Size*Size*4;
        while(remaining>0)
        {
            int n=reader.Read(skip,0,Math.Min(skip.Length,remaining));
            if(n<=0)throw new EndOfStreamException("Street archive");
            remaining-=n;
        }
        if(++Sheets==4)
        {
            for(int i=0;i<Glass.Length;i++)
                Glass[i]=new Finish(new Vector4(Color(),Scalar()),Color(),Scalar(),Scalar());
            for(int i=0;i<Lights.Length;i++)
                Lights[i]=new Torch(Number(0,Zones-1),new Vector3(Scalar(-60,60),Scalar(50,120),Scalar(-60,60)),
                                    Scalar(.01f,30),Color(),Scalar(.001f,60));
        }
    }

    internal Leaf Next()
    {
        Require(Sheets==4&&!Ready,"load order");
        int district=Number(0,Zones-1),tier=Number(0,2),joint=Number(0,311),material=Number(0,Glass.Length);
        Require(joint==6||joint==19||joint>=300,"unsupported motion");
        int count=Number(3,820000);
        int size=Number(3,2800000);
        Require(size%3==0 && Triangles+size/3<=4300000,"face count");
        Point[] v=Chunk<Point>(count);
        int[] f=Chunk<int>(size);
        foreach(ref readonly var p in v.AsSpan())
        {
            float n=p.Normal.LengthSquared();
            if(!(n>.996f&&n<1.004f&&p.Position.LengthSquared()<23000&&float.IsFinite(p.UV.LengthSquared())))
                throw new InvalidDataException("F30 street point");
        }
        foreach(int id in f)if((uint)id>=(uint)v.Length)throw new InvalidDataException("F30 street face");
        Triangles+=size/3;
        if(++Loaded==Length)Require(reader.BaseStream.ReadByte()<0,"trailing mesh");
        return new Leaf(district,tier,joint,material,v,f);
    }

    public void Dispose()=>reader.Dispose();
}
