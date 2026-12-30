using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using static System.MathF;

namespace Princeps.Transit;

// This reader and the geometry are independent of Unity. They can be
// prepared on a worker. HDR colour and material coverage remain separate.
internal sealed class Convection
{
    internal const int Tile=256,Side=2048,Levels=2;
    internal const float Power=20;
    internal const string Key="Convection.dat";
    internal const string StoneKey="Sinter";
    internal readonly byte[] Column=new byte[Side*Side*Levels*4];
    internal readonly byte[] Soil=new byte[256*256*4];
    internal readonly byte[] Spectrum=new byte[32*256*4];
    internal readonly byte[] Vector=new byte[256*256*4];

    static void Fill(Stream image,Span<byte> buffer)
    {
        using var reader=new ZLibStream(image,CompressionMode.Decompress,true);
        while(!buffer.IsEmpty)
        {
            int n=reader.Read(buffer);
            if(n<=0)throw new InvalidDataException("Incomplete flow texture");
            buffer=buffer[n..];
        }
        if(reader.ReadByte()!=-1)throw new InvalidDataException("Excess flow data");
    }

    internal static Convection Prepare(Func<string,Stream> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        var maps=new Convection();
        using(var data=open(Key))
        using(var r=new BinaryReader(data,Encoding.ASCII,true))
        {
            if(data.CanSeek&&data.Length>44000000||Encoding.ASCII.GetString(r.ReadBytes(8))!="AIAVOL01"||
               r.ReadInt32()!=Levels||r.ReadInt32()!=Side||r.ReadInt32()!=Tile||r.ReadSingle()!=Power)
                throw new InvalidDataException("Unsupported convection data");
            Fill(data,maps.Column);
        }
        using(var data=open(StoneKey))Fill(data,maps.Soil);
        maps.Tables();
        Eruption.Prime();
        return maps;
    }

    static byte Encode(float v)
    {
        float s=v/Power;
        return (byte)Math.Clamp((int)Round(255*(s<=.0031308f?12.92f*s:1.055f*Pow(s,1/2.4f)-.055f)),0,255);
    }
    void Tables()
    {
        // Each vertex projects onto a signed two-component table in
        // refraction space, and a linear-opacity spectral curve in colour.
        Vector3[] ramp={
            new(.008f,.005f,.004f),new(.087f,.041f,.024f),new(.41f,.361f,.316f),new(.706f,.754f,.78f),
            new(3.22f,8.01f,10.7f),new(17.4f,18.7f,19.5f),new(18.77f,10.16f,3.26f),new(11.2f,2.97f,.208f),
            new(4.375f,.599f,.044f),new(.651f,.055f,.003f),new(.002f,.001f,.001f),new(.028f,.021f,.019f),
            new(.143f,.073f,.042f),new(.251f,.161f,.082f)
        };
        for(int y=0;y<256;y++)
        for(int x=0;x<256;x++)
        {
            int k=(y*256+x)*4;
            Vector[k]=(byte)x;Vector[k+1]=(byte)y;
            Vector[k+2]=(byte)Min(255,Round(1.155f*Sqrt((x-127.5f)*(x-127.5f)+(y-127.5f)*(y-127.5f))));
            Vector[k+3]=255;
            if(x>=32)continue;
            int j=(y*32+x)*4;
            var rgb=ramp[Math.Min(x,ramp.Length-1)];
            Spectrum[j]=Encode(rgb.X);
            Spectrum[j+1]=Encode(rgb.Y);
            Spectrum[j+2]=Encode(rgb.Z);
            Spectrum[j+3]=(byte)y;
        }
    }
}
