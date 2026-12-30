using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using Demeisen.F30.Rig;

namespace Princeps.Sunreach;

// The original palette has only rigid faces. Most of the vertices travel
// with the church. Keep its full geometry and let a transform carry it.
internal sealed class PlateBatch
{
    internal sealed class Piece
    {
        internal readonly int Joint;
        internal readonly int[] Source;
        internal readonly List<int> Materials=new();
        internal readonly List<int[]> Draw=new();
        internal int Faces;
        internal bool Blade;
        internal Piece(int joint,int count)
        {
            Joint=joint;
            Source=new int[count];
        }
    }

    internal readonly Piece[] Pieces;
    internal readonly Matrix4x4[] Bind;
    internal readonly Part Module;
    readonly byte[] data;
    readonly int vertexOffset;
    readonly int indexOffset;
    internal ReadOnlySpan<Vertex> Vertices=>MemoryMarshal.Cast<byte,Vertex>(
        data.AsSpan(vertexOffset,Module.Vertices*56));
    internal ReadOnlySpan<int> Triangles=>MemoryMarshal.Cast<byte,int>(
        data.AsSpan(indexOffset,Module.Triangles*12));

    // Keep all small or articulated items in the original skinned draw.
    // Grouping every joint independently would add over a thousand draws.
    static int Carrier(int joint)=>joint switch {6=>1,251=>2,_=>0};

    internal PlateBatch(Part part,Machine rig)
    {
        Module=part;
        data=Skins.ReadFile(part.File,part.Hash,24,81000000);
        var check=Skins.Parse(data,rig);
        Require(check.Vertices==part.Vertices&&check.Faces==part.Triangles&&
            check.Counts.AsSpan().SequenceEqual(part.IndexCounts));
        indexOffset=data.Length-8*check.Slots-12*check.Faces;
        vertexOffset=indexOffset-check.Vertices*56;
        Bind=ReadBinds(data.AsSpan(24,vertexOffset-24),rig.Joints);
        Pieces=Split(Vertices,Triangles,part);
    }

    static void Require(bool value)
    {
        if(!value)throw new InvalidDataException("F30 rigid partition");
    }

    static Matrix4x4[] ReadBinds(ReadOnlySpan<byte> table,int count)
    {
        var matrices=new Matrix4x4[count];
        for(int j=0;j<count;j++)
        {
            int n=BitConverter.ToUInt16(table);
            table=table[(n+2)..];
            matrices[j]=Matrix4x4.Transpose(MemoryMarshal.Read<Matrix4x4>(table));
            table=table[64..];
        }
        Require(table.IsEmpty);
        return matrices;
    }

    static Piece[] Split(ReadOnlySpan<Vertex> raw,ReadOnlySpan<int> indices,Part part)
    {
        Span<int> count=stackalloc int[3];
        count.Clear();
        var local=new int[raw.Length];
        for(int i=0;i<raw.Length;i++)local[i]=count[Carrier(raw[i].Joint)]++;
        var all=new[]{new Piece(-1,count[0]),new Piece(6,count[1]),new Piece(251,count[2])};
        for(int i=0;i<raw.Length;i++)
        {
            var piece=all[Carrier(raw[i].Joint)];
            piece.Source[local[i]]=i;
            if(i>=part.EdgeStart&&i<part.EdgeStart+part.EdgeCount)piece.Blade=true;
        }
        int start=0;
        var runs=new int[3][];
        for(int slot=0;slot<part.Materials.Length;slot++)
        {
            int end=start+part.IndexCounts[slot];
            count.Clear();
            // Skins.Parse verifies that all three indices use the same joint.
            for(int a=start;a<end;a+=3)count[Carrier(raw[indices[a]].Joint)]+=3;
            for(int k=0;k<all.Length;k++)if(count[k]>0)
            {
                var piece=all[k];
                runs[k]=new int[count[k]];
                piece.Materials.Add(part.Materials[slot]);
                piece.Draw.Add(runs[k]);
                piece.Faces+=count[k]/3;
            }
            count.Clear();
            for(int a=start;a<end;a+=3)
            {
                int k=Carrier(raw[indices[a]].Joint),b=count[k];
                var draw=runs[k];
                draw[b]=local[indices[a]];
                draw[b+1]=local[indices[a+1]];
                draw[b+2]=local[indices[a+2]];
                count[k]=b+3;
            }
            start=end;
        }
        Require(start==indices.Length&&all[0].Faces+all[1].Faces+all[2].Faces==part.Triangles);
        foreach(var p in all)Require((p.Source.Length==0)==(p.Faces==0));
        return Array.FindAll(all,p=>p.Faces>0);
    }
}
