using System;
using System.IO;
using System.Numerics;
using System.Text;

namespace Princeps.Transit;

// Intact, local truecolour TGA data. Only the measured, bounded 24/32 bit
// layouts are accepted. Unpack into one game texture in bottom-up UV order.
internal sealed class ImpactAtlas
{
    internal const string Key="Strike.fx";
    internal const int Size=1024,Frames=129;
    internal readonly Vector4[] UV=new Vector4[Frames];

    internal ImpactAtlas(Stream input,Span<byte> rgba)
    {
        ArgumentNullException.ThrowIfNull(input);
        if(rgba.Length!=Size*Size*4)throw new ArgumentException("Atlas capacity");
        rgba.Clear();
        using var file=new BinaryReader(input,Encoding.UTF8,true);
        if(Encoding.ASCII.GetString(file.ReadBytes(8))!="AIASTK01" ||
           file.ReadInt32()!=Frames || file.ReadInt32()!=Size)throw new InvalidDataException("Strike header");
        var previous=new (int x,int y,int w,int h)[Frames];
        int total=0;
        for(int i=0;i<Frames;i++)
        {
            int x=file.ReadUInt16(),y=file.ReadUInt16(),n=file.ReadInt32();
            if(n is <19 or >180000 || (total+=n)>4400000)throw new InvalidDataException("Strike extent");
            var bytes=file.ReadBytes(n);
            if(bytes.Length!=n)throw new EndOfStreamException();
            int w=bytes[12]+256*bytes[13],h=bytes[14]+256*bytes[15];
            if(bytes[1]!=0 || bytes[2] is not (2 or 10) || bytes[16]!=(i<17 ? 24 : 32) ||
               bytes[17] is not (0 or 8 or 32 or 40) || w is <2 or >256 || h is <2 or >256 ||
               x+w>Size || y+h>Size)throw new InvalidDataException("Strike material");
            for(int j=0;j<i;j++)
            {
                var a=previous[j];
                if(x<a.x+a.w && x+w>a.x && y<a.y+a.h && y+h>a.y)
                    throw new InvalidDataException("Strike overlap");
            }
            previous[i]=(x,y,w,h);
            UV[i]=new Vector4(x+.51f,y+.51f,x+w-.51f,y+h-.51f)/Size;
            Decode(bytes,x,y,w,h,rgba);
        }
        if(input.ReadByte()!=-1)throw new InvalidDataException("Strike trailer");
    }

    static void Decode(byte[] src,int x,int y,int w,int h,Span<byte> dst)
    {
        int offset=18+src[0],bpp=src[16]/8;
        bool reverse=(src[17]&32)!=0,rle=src[2]==10;
        int at=0;
        while(at<w*h)
        {
            int length=w*h;
            bool repeat=false;
            if(rle)
            {
                if(offset>=src.Length)throw new InvalidDataException("Strike packet");
                int header=src[offset++];
                repeat=(header&128)!=0;
                length=(header&127)+1;
            }
            int count=(repeat ? 1 : length)*bpp;
            if(at+length>w*h || offset+count>src.Length)throw new InvalidDataException("Strike pixels");
            for(int j=0;j<length;++j,++at)
            {
                int row=at/w;
                int to=4*((y+(reverse ? h-row-1 : row))*Size+x+at%w);
                int from=offset+(repeat ? 0 : j*bpp);
                dst[to]=src[from+2];dst[to+1]=src[from+1];dst[to+2]=src[from];
                dst[to+3]=bpp==4 ? src[from+3] : (byte)255;
            }
            offset+=count;
        }
    }
}
