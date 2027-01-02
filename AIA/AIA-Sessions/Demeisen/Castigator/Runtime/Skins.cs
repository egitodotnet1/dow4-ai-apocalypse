// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Demeisen.F30.Rig;

[StructLayout(LayoutKind.Sequential, Pack=1)]
internal struct Vertex
{
    internal Vector3 P, Normal;
    internal Vector2 Uv;
    internal ushort Joint, Spare1, Spare2, Spare3;
    internal Vector4 Weights;
}

public sealed class SkinSummary
{
    public int Vertices {get; internal set;}
    public int Faces {get; internal set;}
    public int Slots {get; internal set;}
    public int[] Counts {get; internal set;}
    public float[] Low {get; internal set;}
    public float[] High {get; internal set;}
    public float MaxNormalError {get; internal set;}
    public float MaxBindError {get; internal set;}
    public float MaxBindAngleError {get; internal set;}
    public int FlatFaces {get; internal set;}
    public int Carriers {get; internal set;}
}

public static class Skins
{
    static Matrix4x4 Bind(BinaryReader reader)
    {
        // System.Numerics acts on row vectors. File transforms act on columns.
        Matrix4x4 m = new(
            reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),
            reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),
            reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),
            reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
        Validate.Require(m.M41==0 && m.M42==0 && m.M43==0 && m.M44==1,"Affine bind");
        return Matrix4x4.Transpose(m);
    }

    static void Rig(BinaryReader reader, Machine rig, SkinSummary s)
    {
        var rest=new Pose[rig.Joints];
        var world=new Pose[rig.Joints];
        rig.Reset(rest);
        rig.World(rest,world);
        for(int i=0;i<world.Length;++i)
        {
            Validate.Require(Validate.Label(reader)=="AIA_"+i,"Slot order");
            Matrix4x4 inverse=Bind(reader);
            Matrix4x4 pose=Matrix4x4.CreateFromQuaternion(world[i].Rotation);
            pose.Translation=world[i].Position;
            Matrix4x4 test=inverse*pose;
            float position=test.Translation.Length();
            float x=Vector3.Distance(Vector3.TransformNormal(Vector3.UnitX,test),Vector3.UnitX);
            float y=Vector3.Distance(Vector3.TransformNormal(Vector3.UnitY,test),Vector3.UnitY);
            float z=Vector3.Distance(Vector3.TransformNormal(Vector3.UnitZ,test),Vector3.UnitZ);
            float rotation=MathF.Max(x,MathF.Max(y,z));
            Validate.Require(position<.0001f && rotation<.000002f,"Bind mismatch");
            s.MaxBindError=MathF.Max(position,s.MaxBindError);
            s.MaxBindAngleError=MathF.Max(rotation,s.MaxBindAngleError);
        }
    }

    static void Vertices(ReadOnlySpan<Vertex> vertices, int joints, SkinSummary s)
    {
        Vector3 lo=new(float.PositiveInfinity);
        Vector3 hi=new(float.NegativeInfinity);
        var visited=new bool[joints];
        foreach (ref readonly var v in vertices)
        {
            float error=MathF.Abs(v.Normal.LengthSquared()-1);
            Validate.Require(v.P.LengthSquared()<40000 && error<.002f &&
                float.IsFinite(v.Uv.X) && float.IsFinite(v.Uv.Y),"Vertex range");
            Validate.Require(v.Joint<joints && v.Spare1<joints && v.Spare2<joints && v.Spare3<joints &&
                v.Weights==Vector4.UnitX,"Rigid skin weights");
            if (!visited[v.Joint])
            {
                visited[v.Joint]=true;
                ++s.Carriers;
            }
            s.MaxNormalError=MathF.Max(error,s.MaxNormalError);
            lo=Vector3.Min(lo,v.P); hi=Vector3.Max(hi,v.P);
        }
        s.Low=new[]{lo.X,lo.Y,lo.Z};
        s.High=new[]{hi.X,hi.Y,hi.Z};
    }

    static void Indices(ReadOnlySpan<Vertex> vertices, ReadOnlySpan<int> ids, SkinSummary s)
    {
        for (int i=0;i<ids.Length;i+=3)
        {
            int a=ids[i],b=ids[i+1],c=ids[i+2];
            Validate.Require((uint)a<vertices.Length && (uint)b<vertices.Length &&
                (uint)c<vertices.Length,"Vertex index");
            ref readonly var v=ref vertices[a];
            ref readonly var w=ref vertices[b];
            ref readonly var x=ref vertices[c];
            Validate.Require(v.Joint==w.Joint && w.Joint==x.Joint,"Crossing rigid parts");
            Vector3 cross=Vector3.Cross(w.P-v.P,x.P-v.P);
            if (cross.LengthSquared()<1e-20f) ++s.FlatFaces;
        }
    }

    static void Batches(BinaryReader r,SkinSummary s)
    {
        s.Counts=new int[s.Slots];
        int cursor=0;
        for(int i=0;i<s.Slots;++i)
        {
            Validate.Bounded(r,cursor,cursor,"Slot offset");
            int n=Validate.Bounded(r,3,s.Faces*3-cursor,"Slot count");
            Validate.Require(n%3==0,"Slot boundary");
            s.Counts[i]=n;
            cursor+=n;
        }
        Validate.Require(cursor==s.Faces*3,"Slot coverage");
    }

    internal static SkinSummary Parse(byte[] data,Machine rig)
    {
        Validate.Require(BitConverter.IsLittleEndian && Marshal.SizeOf<Vertex>()==56,"Skin layout");
        using var stream=new MemoryStream(data,false);
        using var r=new BinaryReader(stream,Encoding.ASCII,true);
        Validate.Require(Encoding.ASCII.GetString(r.ReadBytes(8))=="MKSKIN01","Skin type");
        SkinSummary s=new();
        s.Vertices=Validate.Bounded(r,3,1000000,"Vertex count");
        int ni=Validate.Bounded(r,3,6000000,"Index count");
        Validate.Require(ni%3==0,"Triangle list");
        s.Faces=ni/3;
        Validate.Bounded(r,rig.Joints,rig.Joints,"Rig size");
        s.Slots=Validate.Bounded(r,1,256,"Slots");
        Rig(r,rig,s);
        int begin=checked((int)stream.Position);
        int tail=checked(begin+s.Vertices*56+ni*4);
        Validate.Require(tail+8*s.Slots==data.Length,"Unexpected skin length");
        var v=MemoryMarshal.Cast<byte,Vertex>(data.AsSpan(begin,s.Vertices*56));
        var ids=MemoryMarshal.Cast<byte,int>(data.AsSpan(tail-ni*4,ni*4));
        Vertices(v,rig.Joints,s);
        Indices(v,ids,s);
        stream.Position=tail;
        Batches(r,s);
        return s;
    }

    internal static byte[] ReadFile(string path,string expected,long min,long max)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan);
        Validate.Require(stream.Length>=min && stream.Length<=max && max<=int.MaxValue,"Unexpected record size");
        var bytes=new byte[checked((int)stream.Length)];
        int at=0;
        while (at<bytes.Length)
        {
            int part=stream.Read(bytes,at,bytes.Length-at);
            if (part==0) throw new EndOfStreamException();
            at+=part;
        }
        Validate.Require(String.Equals(Convert.ToHexString(SHA256.HashData(bytes)),expected,
            StringComparison.OrdinalIgnoreCase),"Content changed");
        return bytes;
    }

    public static SkinSummary Check(string path,string digest,Machine rig)
        => Parse(ReadFile(path,digest,64,81000000),rig);
}
