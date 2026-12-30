using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Princeps.Transit;

// Optional pre-baked mips. Open once on the same worker as TransportData.
// No Unity calls on this path. Only the original cabin owns its 2048² top
// level. Never replace that level or allocate a second copy of it here.
internal sealed class FerryPaint
{
    internal const string Key="Ferry.paint";
    internal const int Budget=16*1024*1024;
    readonly Page[] sheets=new Page[10];
    internal int Pending {get;private set;}
    internal int Bytes {get;private set;}
    internal int Uploaded {get;private set;}
    internal int Fallbacks {get;private set;}

    internal sealed class Page
    {
        internal readonly int Width,Height,Levels,Size;
        internal readonly bool Compressed;
        internal readonly byte[] Payload;
        internal readonly TransportData.Coat Source;
        internal Page(TransportData.Coat src,int levels,bool compact,int size,byte[] pixels)
        {
            Width=src.Size;Height=src.Height;Levels=levels;Compressed=compact;
            Size=size;Payload=pixels;Source=src;
        }
    }
    internal static int BytesAt(int w,int h,bool bc7)=>bc7?16*((w+3)/4)*((h+3)/4):4*w*h;

    // The host already authenticates the embedded stream and both source
    // assets. Independently check its per-page table for an older donor,
    // partial reads or mismatched dimensions before exposing any page.
    static byte[] Read(BinaryReader r,int count)
    {
        byte[] data=new byte[count];
        int pos=0;
        while(pos<count)
        {
            int take=r.Read(data,pos,count-pos);
            if(take<=0)throw new EndOfStreamException();
            pos+=take;
        }
        return data;
    }
    FerryPaint(Stream file,TransportData paint,StationArt controls)
    {
        using var r=new BinaryReader(file,Encoding.ASCII,true);
        if(Encoding.ASCII.GetString(Read(r,8))!="AIAFAR01"||r.ReadInt32()!=8)
            throw new InvalidDataException("Ferry paint header");
        for(int i=1;i<=9;i++)
        {
            if(i==6)continue;
            int slot=r.ReadInt32(),w=r.ReadInt32(),h=r.ReadInt32();
            int format=r.ReadInt32(),mips=r.ReadInt32(),stored=r.ReadInt32();
            var coat=i==9?controls.Paint:paint.Paint[i];
            (int width,int height)=i switch
            {
                1 or 9=>(2048,2048),
                2 or 4=>(1024,1024),
                3=>(512,256),
                5=>(512,1024),
                _=>(512,512)
            };
            if(slot!=i||format!=(i==9?0:1)||w!=width||h!=height||coat==null||
               coat.Size!=w||coat.Height!=h||coat.Rgba.Length!=w*h*4)
                throw new InvalidDataException("Ferry coat identity");
            int size=0,n=0,x=w,y=h;
            bool bc=slot!=9;
            for(;;)
            {
                size+=BytesAt(x,y,bc);n++;
                if(x==1&&y==1)break;
                x=Math.Max(1,x/2);
                y=Math.Max(1,y/2);
            }
            if(n!=mips||stored!=size-(bc?0:w*h*4)||stored<=0||stored>Budget-Bytes)
                throw new InvalidDataException("Ferry mip length");
            byte[] expected=Read(r,32),sum=Read(r,32);
            if(!SHA256.HashData(coat.Rgba).AsSpan().SequenceEqual(expected))
                throw new InvalidDataException("Ferry paint source mismatch");
            var data=Read(r,stored);
            if(!SHA256.HashData(data).AsSpan().SequenceEqual(sum))
                throw new InvalidDataException("Ferry paint data mismatch");
            sheets[slot]=new Page(coat,n,bc,size,data);
            Bytes+=stored;
            Pending++;
        }
        if(file.ReadByte()!=-1)throw new InvalidDataException("Ferry paint trailer");
    }

    internal static FerryPaint TryOpen(Func<string,Stream> open,TransportData paint,StationArt controls,out string reason)
    {
        if(open==null||paint==null||controls==null){reason="disabled";return null;}
        try
        {
            using var file=open(Key);
            if(file==null||!file.CanRead){reason="absent";return null;}
            var book=new FerryPaint(file,paint,controls);
            reason="ready";return book;
        }
        catch(Exception error) when (error is not OutOfMemoryException)
        {
            reason=error.Message;
            return null;
        }
    }

    // Single main-thread consumer. A rejected page releases its storage too.
    internal Page Take(int slot,TransportData.Coat coat,bool supported)
    {
        if((uint)slot>=sheets.Length)return null;
        var page=sheets[slot];
        if(page==null)return null;
        sheets[slot]=null;
        Pending--;
        Bytes-=page.Payload.Length;
        if(supported&&ReferenceEquals(coat,page.Source))return page;
        Fallbacks++;
        return null;
    }
    internal void Result(bool success)
    {
        if(success)Uploaded++;
        else Fallbacks++;
    }
}
