using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using static Princeps.Transit.TransportData;

namespace Princeps.Transit;

// Optional close view stays separate from the immutable hull & projectile mesh.
internal sealed class StationArt
{
    internal readonly SpanGroup[] Stations;
    internal readonly Coat Paint;

    static T[] Read<T>(BinaryReader r,int n) where T:unmanaged
    {
        T[] result=new T[n];
        var bytes=MemoryMarshal.AsBytes(result.AsSpan());
        while(!bytes.IsEmpty)
        {
            int count=r.Read(bytes);
            if(count<=0)throw new EndOfStreamException();
            bytes=bytes[count..];
        }
        return result;
    }
    internal StationArt(Stream src)
    {
        using var zip=new ZLibStream(src,CompressionMode.Decompress);
        using var r=new BinaryReader(zip);
        if(Encoding.ASCII.GetString(r.ReadBytes(8))!="VTOLPCB1")throw new InvalidDataException("Cockpit format");
        var pixels=Read<byte>(r,4*2048*2048);
        var pieces=new SpanGroup[5];
        for(int i=0;i<pieces.Length;i++)
        {
            int n=r.ReadInt32(),count=r.ReadInt32();
            if(n<3||n>=20000||count<3||count>60000||count%3!=0)
                throw new InvalidDataException("Instrument dimensions");
            float[] v=Read<float>(r,8*n);
            int[] indices=Read<int>(r,count);
            for(int j=0;j<v.Length;j++)
            {
                float t=v[j];
                if(!float.IsFinite(t)||Math.Abs(t)>16||
                   (j%8>=6&&(t<0||t>1))||(i==0&&j%8==2&&t<=3.8f)||
                   (i==1&&((j%8==1&&t>=5.27f)||(j%8==2&&t<=9.78f))))
                    throw new InvalidDataException("Instrument placement");
            }
            foreach(int f in indices)if((uint)f>=(uint)n)throw new InvalidDataException("Instrument faces");
            pieces[i]=new(0,9,v,indices);
        }
        if(zip.ReadByte()!=-1)throw new InvalidDataException("Unexpected station data");
        Paint=new(2048,2048,pixels);
        Stations=pieces;
    }
}
