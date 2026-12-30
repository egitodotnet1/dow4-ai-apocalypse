using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;

namespace Princeps.Transit;

// Recorded intensity and transverse width. Each key is an independent block,
// so seeking, skipping frames and changing camera never reconstruct history.
public sealed class RailBank
{
    public const string Key="RailVolume.aia";
    public const int Width=448,Height=216,PortWidth=584,PortHeight=22,StripLength=40;
    internal const ulong Magic=0x353054454A414941UL; // AIAJET05
    const int First=RailClock.First,Start=RailClock.Start,Count=RailClock.Count;
    readonly int[] offsets=new int[Count+1];
    readonly byte[] archive,ports=new byte[PortWidth*PortHeight*3],air=new byte[Width*Height*4];
    int loaded;
    public int SourceFrame{get;private set;}
    public float Age{get;private set;}
    public float Strength{get;private set;}
    public bool Active=>SourceFrame!=0;
    public bool NewRound=>SourceFrame>=Start && SourceFrame<2607;
    public ReadOnlySpan<byte> PortPixels=>Active?ports:ReadOnlySpan<byte>.Empty;
    public ReadOnlySpan<byte> ReflectionPixels=>Active?archive.AsSpan(offsets[SourceFrame-First],StripLength*3):ReadOnlySpan<byte>.Empty;
    public ReadOnlySpan<byte> DischargePixels=>Active?air:ReadOnlySpan<byte>.Empty;
    internal byte[] Profile=>air;

    // Leave the provider stream open. Read from the current offset without seeking.
    public RailBank(Stream input)
    {
        using var r=new BinaryReader(input,System.Text.Encoding.UTF8,true);
        Check(r.ReadUInt64()==Magic);
        int bytes=r.ReadInt32();
        Check(bytes>0 && bytes<=32*1024*1024);
        var digest=r.ReadBytes(32);
        Check(digest.Length==32);
        archive=r.ReadBytes(bytes);
        Check(archive.Length==bytes&&input.ReadByte()==-1&&SHA256.HashData(archive).AsSpan().SequenceEqual(digest));
        int n=(Count+1)*4;
        Check(n<=bytes);
        for(int i=0;i<=Count;i++)
        {
            int at=BinaryPrimitives.ReadInt32LittleEndian(archive.AsSpan(i*4));
            Check(at<=bytes&&(i==0?at==n:at>offsets[i-1]+StripLength*3));
            offsets[i]=at;
        }
        Check(offsets[Count]==bytes);
    }
    static void Check(bool pass)
    {
        if(!pass)throw new InvalidDataException("Invalid railgun exposure data");
    }
    public bool Seek(float age)
    {
        int next=RailClock.Frame(age);
        if(next==0){Clear();return false;}
        if(next!=loaded)
        {
            Clear();
            int old=loaded;
            loaded=0;
            int i=next-First,s=offsets[i]+StripLength*3;
            var encoded=archive.AsSpan(s,offsets[i+1]-s);
            int cursor=ReadRgb(encoded,ports,ReadOnlySpan<byte>.Empty);
            if(next<Start)
            {
                if(old>=Start||old==0)Array.Clear(air);
            }
            else
            {
                Check(cursor+Width<encoded.Length);
                var width=encoded.Slice(cursor,Width);
                cursor+=Width;
                cursor+=ReadRgb(encoded.Slice(cursor),air,width);
            }
            Check(cursor==encoded.Length);
            loaded=next;
        }
        Age=age;
        SourceFrame=next;
        Strength=RailClock.Strength(age);
        return true;
    }
    public void Clear(){SourceFrame=0;Age=0;Strength=0;}

    // RGB runs and reversible colour increments. The recording's measured
    // sigma is constant down each column. Preserve its original byte exactly.
    static int ReadRgb(ReadOnlySpan<byte> src,Span<byte> dst,ReadOnlySpan<byte> sigma)
    {
        int s=0,d=0,x=0,r=0,g=0,b=0;
        while(d<dst.Length)
        {
            Check(s<src.Length);
            int op=src[s++],count=1;
            if(op>=128&&op<192)count=op-127;
            else if(op>=192)
            {
                Check(s<src.Length);
                int delta=op-224,br=src[s++];
                r+=delta+(br>>4)-8;
                g+=delta;
                b+=delta+(br&15)-8;
            }
            else if(op==0)
            {
                Check(s+2<=src.Length);
                count=src[s]|(src[s+1]<<8);s+=2;
                Check(count>64);
            }
            else if(op==127)
            {
                Check(s+3<=src.Length);
                r=src[s++];g=src[s++];b=src[s++];
            }
            else
            {
                Check(op<=125);
                int delta=op-1;
                r+=delta/25-2;
                g+=(delta/5)%5-2;
                b+=delta%5-2;
            }
            Check((uint)(r|g|b)<=255 && d+count*(sigma.IsEmpty?3:4)<=dst.Length);
            do
            {
                dst[d++]=(byte)r;
                dst[d++]=(byte)g;
                dst[d++]=(byte)b;
                if(!sigma.IsEmpty)
                {
                    dst[d++]=sigma[x++];
                    if(x==Width)x=0;
                }
            }while(--count!=0);
        }
        return s;
    }
}
