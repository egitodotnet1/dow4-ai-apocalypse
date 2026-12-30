using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;

namespace Princeps.Sunreach;

// CPU-only stream. One level set may be waiting while Unity uploads its
// predecessor. Never construct an engine asset on this worker.
internal sealed class CoatBook : IDisposable
{
    internal const int Legacy=17,Total=20;
    internal readonly record struct Page(int Id,int Width,int Height,int Levels,bool Compressed,byte[] Pixels);
    readonly Func<Stream> open;
    BinaryReader input;
    Task<Page> next;
    int count;
    internal bool Waiting=>next!=null&&!next.IsCompleted;
    internal int Count=>count;
    internal long Uploaded {get;private set;}

    internal CoatBook(Func<Stream> stream)
    {
        open=stream;
        next=Task.Run(()=>Read(0));
    }

    internal static int ChainSize(int w,int h,bool blocks,out int levels)
    {
        int bytes=0;
        levels=0;
        while(true)
        {
            bytes=checked(bytes+(blocks?Math.Max(4,w)*Math.Max(4,h):4*w*h));
            levels++;
            if(w==1&&h==1)return bytes;
            w=Math.Max(w/2,1);
            h=Math.Max(h/2,1);
        }
    }

    Page Read(int id)
    {
        if(id==0)
        {
            input=new BinaryReader(new ZLibStream(open(),CompressionMode.Decompress));
            count=System.Text.Encoding.ASCII.GetString(input.ReadBytes(8)) switch
            {
                "F30SKIN1"=>Legacy,"F30BC701"=>Total,
                _=>throw new InvalidDataException("Crown materials")
            };
        }
        int w=input.ReadInt32(),h=input.ReadInt32();
        int nominal=id switch {17=>8192,18 or 19=>4096,<4 or 5 or 6 or 7=>2048,_=>1024};
        if(id>=count||w!=nominal||h!=(id is 5 or 6 or 7?1024:nominal))
            throw new InvalidDataException("Sheet dimensions "+id);
        bool blocks=count==Total&&id!=4;
        int size=ChainSize(w,h,blocks,out int levels);
        if(count==Legacy)size=w*h*4;
        else if(input.ReadInt32()!=size)throw new InvalidDataException("Mipmap lengths "+id);
        byte[] data=input.ReadBytes(size);
        if(data.Length!=size)throw new EndOfStreamException("Paint "+id);
        if(id==count-1)
        {
            if(input.BaseStream.ReadByte()!=-1)throw new InvalidDataException("Trailing coat");
            input.Dispose();
            input=null;
        }
        return new(id,w,h,count==Legacy?1:levels,blocks,data);
    }

    internal Page Take(int index)
    {
        var page=next.GetAwaiter().GetResult();
        if(page.Id!=index)throw new InvalidDataException("Out of sequence");
        Uploaded+=page.Pixels.Length;
        next=index+1<count?Task.Run(()=>Read(index+1)):null;
        return page;
    }

    public void Dispose()
    {
        // A worker may still be finishing a page on an early mission exit.
        var pending=next;
        next=null;
        if(pending!=null&&!pending.IsCompleted)
            pending.ContinueWith(t=>{_ = t.Exception;input?.Dispose();},TaskScheduler.Default);
        else
        {
            _ = pending?.Exception;
            input?.Dispose();
        }
    }
}
