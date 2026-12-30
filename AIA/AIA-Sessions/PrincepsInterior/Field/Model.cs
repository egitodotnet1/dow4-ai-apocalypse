using System;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public readonly record struct Vertex(Vector3 Point,Vector3 Normal,Vector2 UV,int[] Bones,float[] Weights);

// The supplied unit_am_assassin has exactly two material slots. Its rifle must never be instantiated twice.
public sealed partial class Model
{
    public const string Skin="4a8a29c3330d0b5f8e808a2ca160a649644181d94efcfda5d9280ffa710ac60f";
    public const string Coat="afac3dec087e0069cef6c0d399604ddf81f09f48d85704a5e47db583e9507679";
    public const string Stock="f93a05bbc2fcee758bc12abc147f140436c55ac2495486e2ddc1c34332505afc";
    public const float Scale=1.82f/2.5749493f;
    public const float WeaponScale=.577f;
    public static readonly Vector3 Grip=new(.2815f,2.034f,.887f);
    public static readonly Vector3 Barrel=new(.2815f,2.207f,2.68263f);
    public static readonly Vector3 Axis=(Barrel-Grip)*WeaponScale;
    public readonly Vector3[] Pivot=new Vector3[136];
    public readonly string[] Labels=new string[136];
    public readonly Vertex[] Mesh=new Vertex[4300];
    public readonly int[] Whole,View,Gun;
    public const int Trigger=13, Sling=14;
    public static byte[] Pinned(string path,string expected)
    {
        var f=new FileInfo(path);
        if(!f.Exists || f.Length>32*1024*1024) throw new InvalidDataException("Missing Vindicare asset");
        var data=File.ReadAllBytes(path);
        if(Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant()!=expected)
            throw new InvalidDataException("Vindicare revision "+f.Name);
        return data;
    }

    static void Check(bool ok) { if(!ok) throw new InvalidDataException("Unexpected unit_am_assassin rig"); }
    public Model(string path)
    {
        using var stream=new MemoryStream(Pinned(path,Skin),false);
        using var r=new BinaryReader(stream,Encoding.UTF8);
        Check(new string(r.ReadChars(8))=="MKSKIN01" && r.ReadInt32()==4300 && r.ReadInt32()==12921 &&
              r.ReadInt32()==136 && r.ReadInt32()==2);
        float F()=>r.ReadSingle();
        Vector3 V()=>new(F(),F(),F());
        for(int i=0;i<Pivot.Length;i++)
        {
            Labels[i]=Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16()));
            // Transpose source row-major column transforms for System.Numerics.
            var inv=Matrix4x4.Transpose(new(F(),F(),F(),F(), F(),F(),F(),F(), F(),F(),F(),F(), F(),F(),F(),F()));
            Check(Matrix4x4.Invert(inv,out Matrix4x4 b));
            Pivot[i]=b.Translation*Scale;
        }
        Check(Labels[12]=="R_hand_JNT" && Labels[40]=="L_hand_JNT" && Labels[Trigger]=="att_R_hand" &&
              Labels[Sling]=="boltsniperrope_JNT" && MathF.Abs(Pivot[12].Y-1f)<.01f);
        for(int i=0;i<Mesh.Length;i++)
        {
            var xyz=V(); var normal=V();
            Vector2 uv=new(F(),F());
            int[] joints={r.ReadUInt16(),r.ReadUInt16(),r.ReadUInt16(),r.ReadUInt16()};
            float[] weight={F(),F(),F(),F()};
            bool gun=i>=1718;
            int best=0;
            for(int j=0;j<4;j++)
            {
                Check(joints[j]<136 && weight[j]>=0 && weight[j]<=1);
                if(weight[j]>0) Check((joints[j] is Trigger or Sling)==gun);
                if(weight[j]>weight[best]) best=j;
            }
            Check(Math.Abs(weight[0]+weight[1]+weight[2]+weight[3]-1)<1e-4);
            (weight[0],weight[best])=(weight[best],weight[0]);
            (joints[0],joints[best])=(joints[best],joints[0]);
            Mesh[i]=new(gun?(xyz-Grip)*WeaponScale:xyz*Scale,normal,uv,joints,weight);
        }
        int[] Read(int n,bool weapon)
        {
            var ix=new int[n];
            for(int i=0;i<n;i++)
            {
                ix[i]=r.ReadInt32();
                Check(ix[i]>=0 && ix[i]<Mesh.Length && (ix[i]>=1718)==weapon);
            }
            return ix;
        }
        Whole=Read(5427,false); Gun=Read(7494,true);
        Check(r.ReadInt32()==0 && r.ReadInt32()==5427 && r.ReadInt32()==5427 &&
              r.ReadInt32()==7494 && stream.Position==stream.Length);
        var view=new System.Collections.Generic.List<int>();
        for(int i=0;i<Whole.Length;i+=3)
        {
            bool head=false;
            for(int k=i;k<i+3;k++)
            {
                var v=Mesh[Whole[k]];
                if(v.Bones[0]==5 || (v.Bones[0]==3 && v.Point.Y>1.48f)) head=true;
            }
            if(head) continue;
            for(int k=i;k<i+3;k++) view.Add(Whole[k]);
        }
        View=view.ToArray();
        Groups=new[]{Whole};
        FirstGroups=new[]{View};
        Check(View.Length>2400);
    }
}

public readonly record struct Link(Vector3 Shift, Quaternion Turn)
{
    public static Link Neutral=>new(Zero,Quaternion.Identity);
    public static Link Place(Vector3 from, Vector3 to, Quaternion rotation) =>
        new(to-Transform(from,rotation),rotation);
    public Vector3 Apply(Vector3 point)=>Transform(point,Turn)+Shift;
    public Link Attach(Link child)=>new(Apply(child.Shift),Quaternion.Normalize(Turn*child.Turn));
    public static Link Mix(Link a,Link b,float u)=>new(Lerp(a.Shift,b.Shift,u),Quaternion.Slerp(a.Turn,b.Turn,u));
}
