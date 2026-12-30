using System;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Princeps.Transit;

// Optional Lighter02 art, checked without touching Unity. No worker writes
// back to the flight skin or to the original shared cabin plate.
public sealed class MetalBook
{
    public const string Key="AirMetal.pack";
    public const int Size=16085704, TextureBytes=16078372;
    public const string Digest="0228A325A86BCC3B560318A49FC05488567F1A7EE84F479B8A17AE3022CDA178";
    readonly Chart[] charts=new Chart[7];
    internal readonly Page[] Pages=new Page[8];
    public int FittedVertices {get;}
    public int Samples {get;}

    public sealed class Chart
    {
        readonly int[] keys;
        readonly Vector2[] values;
        readonly byte[] digest;
        public int Count=>keys.Length;
        public int VertexCount {get;}
        public ReadOnlySpan<int> Index=>keys;
        public ReadOnlySpan<Vector2> Coordinates=>values;
        internal Chart(int group,BinaryReader reader)
        {
            if(reader.ReadInt32()!=group)throw new InvalidDataException("Door order");
            VertexCount=reader.ReadInt32();
            int count=reader.ReadInt32();
            if(VertexCount<3||VertexCount>75000||count<1||count>512||count>VertexCount)
                throw new InvalidDataException("Door dimensions");
            digest=Read(reader.BaseStream,32);
            keys=new int[count];
            values=new Vector2[count];
            for(int i=0;i<count;i++)
            {
                int key=reader.ReadInt32();
                float x=reader.ReadSingle(),y=reader.ReadSingle();
                if(key<0||key>=VertexCount||(i>0&&key<=keys[i-1])||!(x>0&&x<1&&y>0&&y<1))
                    throw new InvalidDataException("Door chart");
                keys[i]=key;
                values[i]=new(x,y);
            }
        }

        internal bool Matches(ReadOnlySpan<float> vertices)
        {
            if(vertices.Length!=8*VertexCount)return false;
            Span<byte> test=stackalloc byte[32];
            SHA256.HashData(MemoryMarshal.AsBytes(vertices),test);
            return test.SequenceEqual(digest);
        }
    }

    internal sealed class Page
    {
        internal readonly int Slot,Layer,Width,Height,Levels;
        internal readonly byte[] Pixels;
        internal Page(int id,BinaryReader reader,ref int budget)
        {
            Slot=reader.ReadInt32();
            Layer=reader.ReadInt32();
            Width=reader.ReadInt32();
            Height=reader.ReadInt32();
            Levels=reader.ReadInt32();
            int bytes=reader.ReadInt32();
            (int slot,int layer,int w,int h)=id switch {
                0=>(0,0,2048,2048),1=>(0,1,1024,1024),2=>(0,2,2048,2048),
                3=>(1,1,1024,1024),4=>(1,2,1024,1024),
                5=>(5,1,256,512),6=>(5,2,256,512),7=>(0,3,256,256),
                _=>throw new InvalidDataException("Airframe page")};
            if(Slot!=slot||Layer!=layer||Width!=w||Height!=h)
                throw new InvalidDataException("Airframe channel");
            int levels=0,size=0;
            for(;;)
            {
                size+=layer==3?4*w*h:16*((w+3)/4)*((h+3)/4);
                levels++;
                if(w==1&&h==1)break;
                w=Math.Max(1,w/2);
                h=Math.Max(1,h/2);
            }
            if(size!=bytes||levels!=Levels||budget<bytes)throw new InvalidDataException("Mip chain");
            budget-=bytes;
            Pixels=Read(reader.BaseStream,bytes);
        }
    }

    // Read each upload once. Hash the incoming byte stream without duplicating
    // the 15.33 MiB packet in a second contiguous buffer.
    sealed class DigestStream : Stream
    {
        readonly Stream input;
        readonly IncrementalHash hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        int used;
        public DigestStream(Stream source){input=source;}
        public override bool CanRead=>true;
        public override bool CanSeek=>false;
        public override bool CanWrite=>false;
        public override long Length=>Size;
        public override long Position {get=>used;set=>throw new NotSupportedException();}
        public override void Flush(){}
        public override long Seek(long a,SeekOrigin b)=>throw new NotSupportedException();
        public override void SetLength(long value)=>throw new NotSupportedException();
        public override void Write(byte[] b,int a,int count)=>throw new NotSupportedException();
        public override int Read(byte[] b,int offset,int count)
        {
            int n=input.Read(b,offset,Math.Min(count,Size-used));
            if(n>0){hash.AppendData(b,offset,n);used+=n;}
            return n;
        }
        public void Verify()
        {
            if(used!=Size||input.ReadByte()!=-1||Convert.ToHexString(hash.GetHashAndReset())!=Digest)
                throw new InvalidDataException("Airframe pack mismatch");
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)hash.Dispose();
            base.Dispose(disposing);
        }
    }
    static byte[] Read(Stream file,int size)
    {
        var result=GC.AllocateUninitializedArray<byte>(size);
        int k=0;
        while(k<size)
        {
            int n=file.Read(result,k,size-k);
            if(n<=0)throw new EndOfStreamException("Truncated flight paint");
            k+=n;
        }
        return result;
    }

    public MetalBook(Func<string,Stream> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        using var source=open(Key);
        if(!BitConverter.IsLittleEndian||source==null||!source.CanRead||
            source.CanSeek&&source.Length-source.Position!=Size)throw new InvalidDataException("Airframe length");
        using var input=new DigestStream(source);
        using var r=new BinaryReader(input,System.Text.Encoding.ASCII,true);
        if(System.Text.Encoding.ASCII.GetString(Read(input,8))!="AIRHIDE1"||
            r.ReadInt32()!=charts.Length||r.ReadInt32()!=Pages.Length)
            throw new InvalidDataException("Airframe header");
        for(int i=0;i<charts.Length;i++)
        {
            var map=charts[i]=new Chart(i,r);
            FittedVertices+=map.Count;
            Samples+=map.VertexCount;
        }
        int budget=TextureBytes;
        for(int i=0;i<Pages.Length;i++)Pages[i]=new Page(i,r,ref budget);
        if(budget!=0||FittedVertices!=568)throw new InvalidDataException("Airframe extent");
        input.Verify();
    }
    public static MetalBook Optional(Func<string,Stream> open)
    {
        if(open==null)return null;
        try{return new MetalBook(open);}
        catch(Exception e)when(e is not OutOfMemoryException){return null;}
    }

    public Chart Match(int group,ReadOnlySpan<float> original)
        =>(uint)group<charts.Length&&charts[group].Matches(original)?charts[group]:null;
}
