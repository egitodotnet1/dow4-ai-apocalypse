// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
namespace Demeisen.F30.Bore;

internal sealed record Metal(string Finish,Vector3[] Positions,Vector3[] Normals,Vector2[] Tex,int[] Indices);

internal static class Round
{
    static readonly string[] Names={"gunmetal","steel","rail","brass"};

    static byte[] Open(string body)
    {
        int expected=RoundData.Size;
        if(expected<=100 || expected>4_000_000)
            throw new InvalidDataException("F30 dart size");
        byte[] bytes=new byte[expected];
        using var raw=new MemoryStream(Convert.FromBase64String(body),false);
        using var zip=new GZipStream(raw,CompressionMode.Decompress);
        int read=0;
        while(read<bytes.Length)
        {
            int size=zip.Read(bytes,read,bytes.Length-read);
            if(size<1)throw new InvalidDataException("Incomplete projectile");
            read+=size;
        }
        if(zip.ReadByte()!=-1||!Convert.ToHexString(SHA256.HashData(bytes)).Equals(
            RoundData.Verified,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Unexpected dart");
        return bytes;
    }

    static Vector3 Vector(BinaryReader reader)=>new(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());

    static Metal Read(BinaryReader file,string finish)
    {
        int n=file.ReadInt32(),faces=file.ReadInt32();
        if(n<3||n>=65535||faces<1||faces>20000)throw new InvalidDataException("Projectile bounds");
        var positions=new Vector3[n];
        var normals=new Vector3[n];
        var uv=new Vector2[n];
        var indices=new int[faces*3];
        for(int i=0;i<n;i++)
        {
            var p=Vector(file);
            var a=Vector(file);
            var t=new Vector2(file.ReadSingle(),file.ReadSingle());
            if(!(p.Z<=.00001f && p.Z>=-Release.Length-.00001 && p.X*p.X+p.Y*p.Y<.0324f &&
                 Math.Abs(a.LengthSquared()-1)<.002f && float.IsFinite(t.LengthSquared())))
                throw new InvalidDataException("Projectile channel");
            positions[i]=p;
            normals[i]=a;
            uv[i]=t;
        }
        for(int i=0;i<indices.Length;i++)
        {
            int k=file.ReadUInt16();
            if(k>=n)throw new InvalidDataException("Projectile face");
            indices[i]=k;
        }
        return new Metal(finish,positions,normals,uv,indices);
    }

    internal static Metal[][] Decode(string body=RoundData.Content)
    {
        using var file=new BinaryReader(new MemoryStream(Open(body),false));
        if(Encoding.ASCII.GetString(file.ReadBytes(8))!="F30DART1")throw new InvalidDataException("Projectile format");
        var result=new Metal[3][];
        for(int level=0;level<3;level++)
        {
            result[level]=new Metal[Names.Length];
            float a=1,b=-1;
            int index=0;
            foreach(string finish in Names)
            {
                var piece=Read(file,finish);
                result[level][index++]=piece;
                foreach(var p in piece.Positions){a=Math.Min(a,p.Z);b=Math.Max(b,p.Z);}
            }
            if(!(Math.Abs(a+Release.Length)<1e-6 && Math.Abs(b)<1e-6))
                throw new InvalidDataException("Wrong railgun shot length");
        }
        if(file.BaseStream.Position!=file.BaseStream.Length)throw new InvalidDataException("Extra geometry");
        return result;
    }
}
