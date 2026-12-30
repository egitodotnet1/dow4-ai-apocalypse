using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Princeps.Sunreach;

internal enum ActionTake { Ready, Rest, Watch, Shoot, Run, Throw, Fall, Collapse, Start, Stop }

// The two source armatures use absolute transforms under a common root.
// Keep the pivot with the rotation. Interpolating inverse bind offsets would
// make a soldier's hands and ankles change length between sampled keys.
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct PoseKey(Vector3 Pivot,Quaternion Turn)
{
    internal static PoseKey Mix(in PoseKey a,in PoseKey b,float value)
        =>new(Vector3.Lerp(a.Pivot,b.Pivot,value),Quaternion.Slerp(a.Turn,b.Turn,value));
    internal Vector3 Offset(Vector3 rest)=>Pivot-Vector3.Transform(rest,Turn);
}

internal sealed class Regiment
{
    internal readonly InfantrySkin Guard,Orks;
    internal readonly InfantrySkin Cadian;
    internal Regiment(Stream source)
    {
        using var zip=new ZLibStream(source,CompressionMode.Decompress);
        using var r=new BinaryReader(zip);
        if(r.ReadUInt64()!=0x3130303054474552UL)throw new InvalidDataException("Unknown infantry");
        Guard=new InfantrySkin(r,19);
        Orks=new InfantrySkin(r,33);
        if(zip.ReadByte()!=-1)throw new InvalidDataException("Unexpected infantry bytes");
        using var load=District.Checked(Charter.Uniform,Charter.Weave);
        using var outfit=new ZLibStream(load,CompressionMode.Decompress);
        using var file=new BinaryReader(outfit);
        if(System.Text.Encoding.ASCII.GetString(file.ReadBytes(8))!="CADIAN01")
            throw new InvalidDataException("Unknown Cadian kit");
        Cadian=new InfantrySkin(file,23,true);
        if(outfit.ReadByte()!=-1)throw new InvalidDataException("Unexpected loadout bytes");
    }
    internal InfantrySkin Get(int team)=>team==1?Guard:Orks;
}

internal sealed class InfantrySkin
{
    internal readonly int Joints,Muzzle;
    internal readonly int[] Triangles;
    internal readonly Vector3[] Position,Normal,Rest;
    internal readonly Vector2[] UV;
    internal readonly Vector4[] Influence;
    internal readonly byte[] Indices;
    internal readonly TextureSheet[] Maps=new TextureSheet[2];
    internal readonly Cycle[] Takes=new Cycle[10];
    internal readonly float Height;
    internal readonly bool Regular;
    internal readonly record struct TextureSheet(int Width,int Height,byte[] Pixels);

    internal readonly struct Cycle
    {
        internal readonly int Count;
        internal readonly float Length;
        internal readonly PoseKey[] Poses;
        internal Cycle(BinaryReader r,int joints)
        {
            Count=r.ReadInt32();
            Length=r.ReadSingle();
            if(Count<2||Count>512||!(MathF.Abs(Count-1-30*Length)<.001f))
                throw new InvalidDataException("Source clip rhythm");
            Poses=Copy<PoseKey>(r,Count*joints);
            foreach(var p in Poses)
                if(!(p.Pivot.LengthSquared()<225&&MathF.Abs(p.Turn.LengthSquared()-1)<.001f))
                    throw new InvalidDataException("Damaged joint");
        }
    }

    static T[] Copy<T>(BinaryReader reader,int count) where T:unmanaged
    {
        var values=new T[count];
        var copy=MemoryMarshal.AsBytes(values.AsSpan());
        while(!copy.IsEmpty)
        {
            int n=reader.BaseStream.Read(copy);
            if(n==0)throw new EndOfStreamException();
            copy=copy.Slice(n);
        }
        return values;
    }
    internal InfantrySkin(BinaryReader r,int size,bool regular=false)
    {
        Regular=regular;
        int n=r.ReadInt32(),m=r.ReadInt32();
        Joints=r.ReadInt32();Muzzle=r.ReadInt32();
        int actions=r.ReadInt32();
        Height=r.ReadSingle();
        if(n<300||n>65000||m<300||m>200000||m%3!=0||size!=Joints||Muzzle<0||Muzzle>=Joints||
           actions!=Takes.Length||!(Height>1.7f&&Height<2.3f))throw new InvalidDataException("Regiment layout");
        Position=Copy<Vector3>(r,n);Normal=Copy<Vector3>(r,n);UV=Copy<Vector2>(r,n);
        Influence=Copy<Vector4>(r,n);Rest=Copy<Vector3>(r,Joints);
        Indices=Copy<byte>(r,n*4);Triangles=Copy<int>(r,m);
        foreach(int id in Indices)if(id>=Joints)throw new InvalidDataException("Joint outside rig");
        foreach(int face in Triangles)if((uint)face>=n)throw new InvalidDataException("Vertex outside rig");
        for(int i=0;i<actions;i++)Takes[i]=new Cycle(r,Joints);
        for(int i=0;i<Maps.Length;i++)
        {
            int width=r.ReadInt32(),height=r.ReadInt32();
            int expected=regular?2048:1024;
            if(width!=expected||height!=expected)throw new InvalidDataException("Livery dimensions");
            Maps[i]=new TextureSheet(width,height,Copy<byte>(r,width*height*4));
        }
    }

    internal void Evaluate(ActionTake take,float time,Span<PoseKey> pose,float mix=1)
    {
        if(mix<=0)return;
        var cycle=Takes[(int)take];
        float key=Math.Clamp(time*30,0,cycle.Count-1);
        int a=(int)key,b=Math.Min(cycle.Count-1,a+1);
        int x=a*Joints,y=b*Joints;
        float u=key-a;
        for(int i=0;i<Joints;i++)
        {
            var p=PoseKey.Mix(cycle.Poses[x+i],cycle.Poses[y+i],u);
            pose[i]=mix>=1?p:PoseKey.Mix(pose[i],p,mix);
        }
    }
}
