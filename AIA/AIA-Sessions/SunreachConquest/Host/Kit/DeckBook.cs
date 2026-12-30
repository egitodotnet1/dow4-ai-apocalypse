using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using static Princeps.Transit.TransportData;

namespace Princeps.Transit;

// Private, immutable assembly for the current Lighter02 and Stations02 pair.
// Built on the resource worker. Only the presentation receives these meshes.
// Landed entities, the authoritative airframe, ramp and damage geometry keep
// their original arrays. A different donor or incomplete stream fails closed.
internal sealed class DeckBook
{
    internal const string Key="FlightDeck.vdk";
    internal const string Digest="3276FAD5AA948B4DDEAA920BF7B0606BECCE17DF3CE499ECF984374EF858AC30";
    internal const int Size=10761779,Compressed=974947,Raw=2701406,TextureBytes=9786816;
    internal readonly byte[][] Maps=new byte[4][];
    internal readonly SpanGroup Cabin,Body,Canopy,Gate,Sight,Reduced,Station;
    internal readonly SpanGroup[] Hands=new SpanGroup[4],Movement=new SpanGroup[DeckGyro.Count];
    // Match references as well as slot numbers. Both large door and small dial
    // plates in Stations02 intentionally share Group 0 and Finish 9.
    readonly SpanGroup oldCabin,oldBody,oldCanopy,oldGate;
    internal readonly bool Coated;
    internal readonly HelmBook Fits;
    static void Require(bool value)
    {
        if(!value)throw new InvalidDataException("Valkyrie cockpit data");
    }
    static T[] Read<T>(BinaryReader input,int count) where T:unmanaged
    {
        var result=new T[count];
        var span=MemoryMarshal.AsBytes(result.AsSpan());
        while(!span.IsEmpty)
        {
            int n=input.BaseStream.Read(span);
            if(n==0)throw new EndOfStreamException();
            span=span[n..];
        }
        return result;
    }
    static void Match<T>(BinaryReader r,T[] source) where T:unmanaged
    {
        Span<byte> actual=stackalloc byte[32];
        SHA256.HashData(MemoryMarshal.AsBytes(source.AsSpan()),actual);
        Require(actual.SequenceEqual(r.ReadBytes(32)));
    }
    static SpanGroup Find(TransportData aircraft,int slot)
    {
        SpanGroup result=null;
        foreach(var g in aircraft.Skin)
            if(g.Group==0&&g.Finish==slot){Require(result==null);result=g;}
        Require(result!=null);
        return result;
    }
    static void Stock(BinaryReader r,SpanGroup g)
    {
        Require(g!=null&&g.Group==0);
        Match(r,g.Vertices);Match(r,g.Faces);
    }
    static SpanGroup Mesh(BinaryReader r,int slot,int count,int triangles)
    {
        Require(r.ReadInt32()==count&&r.ReadInt32()==triangles);
        var p=Read<float>(r,count*8);
        var small=Read<ushort>(r,triangles*3);
        var tri=new int[small.Length];
        for(int j=0;j<tri.Length;j++){int i=small[j];Require(i<count);tri[j]=i;}
        for(int j=0;j<p.Length;j++)Require(Math.Abs(p[j])<=24);
        return new(0,slot,p,tri);
    }
    static void Copy(Vector3 point,Vector3 norm,Span<float> row)
    {
        row[0]=point.X;row[1]=point.Y;row[2]=point.Z;
        row[3]=norm.X;row[4]=norm.Y;row[5]=norm.Z;
    }
    static SpanGroup Reuse(float[] from,int[] borrow,int[] indices,HelmFurniture.Set part=null)
    {
        float[] shape=new float[8*borrow.Length];
        for(int j=0;j<borrow.Length;j++)
        {
            var row=shape.AsSpan(8*j,8);
            from.AsSpan(8*borrow[j],8).CopyTo(row);
            if(part!=null)Copy(part.Points[j],part.Normals[j],row);
        }
        return new(0,0,shape,indices);
    }
    static SpanGroup Cut(BinaryReader r,SpanGroup original,int drop,int add,
        HelmHardware h=null,HelmFurniture mounts=null,MetalBook.Chart map=null)
    {
        var vertices=original.Vertices;
        int n=vertices.Length/8;
        var faces=h?.Fixed??original.Faces;
        int number=faces.Length/3;
        Require(r.ReadInt32()==original.Finish&&r.ReadInt32()==n&&r.ReadInt32()*3==original.Faces.Length&&
            r.ReadInt32()==drop&&r.ReadInt32()==add);
        Stock(r,original);
        int[] omit=Read<int>(r,drop),parents=Read<int>(r,add);
        Vector3[] factors=Read<Vector3>(r,add);
        var back=mounts?.Back;
        float[] points=new float[8*(n+add+(back?.Borrow.Length??0))];
        vertices.CopyTo(points,0);
        if(h!=null)
            for(int i=0;i<n;i++)Copy(h.Points[i],h.Normals[i],points.AsSpan(8*i,8));
        if(map!=null)
        {
            for(int k=0;k<map.Count;k++)
            {
                int j=map.Index[k]*8;
                var uv=map.Coordinates[k];
                points[j+6]=uv.X;points[j+7]=uv.Y;
            }
        }
        var t=new int[3*(number-drop)+add+(back?.Faces.Length??0)];
        int mark=0,c=0;
        for(int i=0;i<number;i++)
        {
            if(mark<drop&&i==omit[mark]){mark++;continue;}
            t[c++]=faces[3*i];t[c++]=faces[3*i+1];t[c++]=faces[3*i+2];
        }
        Require(mark==drop);
        for(int j=0;j<add;j++)
        {
            int z=3*parents[j];
            int a=8*faces[z],b=8*faces[z+1],d=8*faces[z+2],index=8*(n+j);
            var f=factors[j];
            Require(f.X>=-.0001f&&f.Y>=-.0001f&&f.Z>=-.0001f&&Math.Abs(f.X+f.Y+f.Z-1)<.0001f);
            for(int m=0;m<8;m++)points[index+m]=points[a+m]*f.X+points[b+m]*f.Y+points[d+m]*f.Z;
            var normal=new Vector3(points[index+3],points[index+4],points[index+5]);
            Require(normal.LengthSquared()>.000001f);
            normal=Vector3.Normalize(normal);
            points[index+3]=normal.X;points[index+4]=normal.Y;points[index+5]=normal.Z;
            t[c++]=n+j;
        }
        if(back!=null)
        {
            int start=n+add;
            for(int j=0;j<back.Borrow.Length;j++)
            {
                var row=points.AsSpan((start+j)*8,8);
                points.AsSpan(8*back.Borrow[j],8).CopyTo(row);
                Copy(back.Points[j],back.Normals[j],row);
            }
            foreach(int i in back.Faces)t[c++]=start+i;
        }
        Require(c==t.Length);
        return new(0,original.Finish,points,t);
    }

    // Texture payloads are already BC7. Check the full known size and
    // digest before inflating the tightly bounded geometry stream.
    byte[] Unpack(Func<string,Stream> open)
    {
        using var src=open(Key);
        Require(src!=null&&src.CanRead&&BitConverter.IsLittleEndian);
        using var r=new BinaryReader(src);
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] Get(int n)
        {
            var a=Read<byte>(r,n);hash.AppendData(a);return a;
        }
        var header=Get(16);
        Require(System.Text.Encoding.ASCII.GetString(header,0,8)=="WING0201"&&BitConverter.ToInt32(header,8)==Compressed&&
            BitConverter.ToInt32(header,12)==Raw);
        for(int k=0;k<4;k++)Maps[k]=Get(k==0?5592432:1398128);
        var payload=Get(Compressed);
        Require(src.ReadByte()==-1&&Convert.ToHexString(hash.GetHashAndReset())==Digest);
        using var memory=new MemoryStream(payload,false);
        using var z=new ZLibStream(memory,CompressionMode.Decompress);
        using var b=new BinaryReader(z);
        var data=Read<byte>(b,Raw);
        Require(z.ReadByte()==-1);
        return data;
    }
    internal DeckBook(Func<string,Stream> open,TransportData aircraft,StationArt instruments,MetalBook metal=null)
    {
        ArgumentNullException.ThrowIfNull(open);
        Require(instruments?.Stations?.Length==5&&aircraft!=null);
        oldCabin=Find(aircraft,0);oldBody=Find(aircraft,1);oldCanopy=Find(aircraft,6);
        oldGate=instruments.Stations[0];
        var h=HelmHardware.Match(oldCabin.Vertices,oldCabin.Faces);
        Require(h!=null);
        var mounts=new HelmFurniture(h);
        var map=metal?.Match(0,oldCabin.Vertices);
        Require(metal==null||map!=null);
        Coated=map!=null;
        using var memory=new MemoryStream(Unpack(open),false);
        using var r=new BinaryReader(memory);
        Cabin=Cut(r,oldCabin,2774,1074,h,mounts,map);
        Body=Cut(r,oldBody,10,84);
        Gate=Cut(r,oldGate,2968,0);
        Stock(r,oldCanopy);
        for(int i=1;i<5;i++)Stock(r,instruments.Stations[i]);
        Canopy=Mesh(r,6,258,82);
        Sight=Mesh(r,6,8,6);
        Reduced=Mesh(r,10,424,220);
        Station=Mesh(r,10,65285,49963);
        for(int i=0;i<2;i++)
        {
            Hands[i]=Reuse(Cabin.Vertices,h.Corners[i],h.Moving[i]);
            var pedal=mounts.Rudder[i];
            Hands[i+2]=Reuse(Cabin.Vertices,pedal.Borrow,pedal.Faces,pedal);
        }
        Movement[0]=Mesh(r,10,3264,3260);
        for(int i=1;i<=4;i++)Movement[i]=Mesh(r,10,132,96);
        for(int i=5;i<=6;i++)Movement[i]=Mesh(r,10,1340,1334);
        Movement[7]=Mesh(r,10,40,20);
        for(int i=8;i<Movement.Length;i++)Movement[i]=Movement[7];
        Require(memory.Position==Raw);
        Fits=HelmBook.Optional(open);
    }
    internal SpanGroup View(SpanGroup p)
        =>ReferenceEquals(p,oldCabin)?Cabin:ReferenceEquals(p,oldBody)?Body:
          ReferenceEquals(p,oldCanopy)?Canopy:ReferenceEquals(p,oldGate)?Gate:p;
    internal static DeckBook Optional(Func<string,Stream> open,TransportData aircraft,StationArt instruments,MetalBook metal=null)
    {
        if(open==null||aircraft==null||instruments==null)return null;
        try{return new DeckBook(open,aircraft,instruments,metal);}
        catch(Exception e)when(e is not OutOfMemoryException){return null;}
    }
}
