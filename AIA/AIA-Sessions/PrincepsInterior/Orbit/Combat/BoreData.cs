using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using Princeps.Sunreach;

namespace Princeps.Ground;

// Both layers share the real sleeve's surfaces. The socket is the recoil
// joint's direct child. Coordinates are metres in the unscaled gun frame.
internal sealed class BoreData
{
    [StructLayout(LayoutKind.Sequential,Pack=4)]
    internal readonly struct Point
    {
        internal readonly Vector3 Position,Normal;
        internal readonly Vector2 Sample;
    }

    internal sealed class Face
    {
        internal readonly Point[] Points;
        internal readonly int[] Triangles;
        internal Face(BinaryReader file,bool port)
        {
            int n=file.ReadInt32(),m=file.ReadInt32();
            Check(n>0&&n<=(port?2300:80000)&&m>0&&m<=(port?3600:156000)&&m%3==0);
            Points=new Point[n];
            Triangles=new int[m];
            Read(file.BaseStream,MemoryMarshal.AsBytes(Points.AsSpan()));
            Read(file.BaseStream,MemoryMarshal.AsBytes(Triangles.AsSpan()));
            foreach(ref readonly Point p in Points.AsSpan())
            {
                Check(p.Position.LengthSquared()<2400&&p.Normal.LengthSquared() is >.996f and <1.004f);
                Check(p.Sample.Y is >=0 and <=1&&p.Sample.X is >-.2f and <1.4f);
                if(port)Check(p.Sample.X is >=0 and <=1&&MathF.Abs(p.Position.X)>1.5f);
            }
            foreach(int k in Triangles)Check((uint)k<(uint)n);
        }
    }

    internal readonly Face[] Sets=new Face[6];

    static void Check(bool good)
    {
        if(!good)throw new InvalidDataException("Railgun housing");
    }

    static void Read(Stream file,Span<byte> bytes)
    {
        while(!bytes.IsEmpty)
        {
            int take=file.Read(bytes);
            if(take<1)throw new EndOfStreamException();
            bytes=bytes.Slice(take);
        }
    }

    internal static BoreData Load()
    {
        using var source=District.Checked(PressureData.Sleeve,PressureData.Digest);
        return new BoreData(source);
    }

    internal BoreData(Stream source)
    {
        using var payload=new ZLibStream(source,CompressionMode.Decompress,true);
        using var file=new BinaryReader(payload);
        Check(BitConverter.IsLittleEndian&&file.ReadUInt64()==0x3130564C53303346UL); // F30SLV01
        for(int i=0;i<Sets.Length;i++)Sets[i]=new Face(file,(i&1)!=0);
        Check(payload.ReadByte()==-1);
    }
}
