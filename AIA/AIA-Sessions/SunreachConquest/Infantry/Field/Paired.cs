using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Only the rigid equipment submesh of the supplied assault template. Leave body and squad with DW4.
public readonly record struct RigidPoint(Vector3 Point,Vector3 Normal,Vector2 UV);
public readonly record struct RigidPiece(RigidPoint[] Points,int[] Indices);
public sealed class Paired
{
    public const string Source="f/891e/Eight_Rounds_Rapid.mkskin";
    public const string Skin="aa4d050ccda103eada4514a07e2e1c57f3d10135f6920243c5e5fc0774e09d0c";
    public const string Atlas="f/a0de/Prime_Mover.png";
    public const string Color="78b1362c467c5b172d0ab2e355ad582d79aa6a1efbdd752ffeb384908dd80e23";
    public static readonly Vector3 Nozzle=new(.001f,.129f,.678f);
    public const float Scale=.86f;
    public readonly RigidPiece Sword,Pistol;
    public static bool Fits(string key)=>key is "unit_am_mx_assault_intercessors" or "unit_spm_asintercessor_chainswd_default";

    static void Need(bool ok)
    {
        if(!ok) throw new InvalidDataException("Unrecognised paired equipment");
    }

    public Paired(string pack)
    {
        using var stream=new MemoryStream(Model.Pinned(Princeps.Ground.GuardFiles.Weapons(pack),Skin),false);
        using var r=new BinaryReader(stream,Encoding.UTF8);
        Need(new string(r.ReadChars(8))=="MKSKIN01" && r.ReadInt32()==3534 && r.ReadInt32()==10866 &&
             r.ReadInt32()==94 && r.ReadInt32()==2);
        float F()=>r.ReadSingle();
        Vector3 V()=>new(F(),F(),F());
        var bind=new Matrix4x4[94];
        const int right=34,left=61;
        for(int i=0;i<bind.Length;i++)
        {
            string label=Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16()));
            if(i==right) Need(label=="att_R_hand");
            if(i==left) Need(label=="att_L_hand");
            bind[i]=Matrix4x4.Transpose(new(F(),F(),F(),F(), F(),F(),F(),F(), F(),F(),F(),F(), F(),F(),F(),F()));
        }
        var points=new RigidPoint[3534];
        var owner=new int[points.Length];
        for(int i=0;i<points.Length;i++)
        {
            var point=V();var normal=V();Vector2 uv=new(F(),F());
            int hand=r.ReadUInt16();
            stream.Position+=6;
            float weight=F();
            stream.Position+=12;
            if(hand!=left && hand!=right || weight!=1) continue;
            owner[i]=hand;
            var p=Transform(point,bind[hand]);
            var n=Normalize(TransformNormal(normal,bind[hand]));
            if(hand==left)
            {
                // Turn the blade out from the palm. Centre the grip in the web of the fist.
                p=new(-p.X,p.Y,.047f-p.Z);
                n=new(-n.X,n.Y,-n.Z);
            }
            Need(float.IsFinite(n.LengthSquared()+p.LengthSquared()+uv.LengthSquared()));
            points[i]=new RigidPoint(p,n,uv);
        }
        stream.Position+=5772*4;
        var indices=new int[5094];
        for(int i=0;i<indices.Length;i++)
        {
            int v=indices[i]=r.ReadInt32();
            Need(v>=0 && v<points.Length && owner[v]!=0 && owner[v]==owner[indices[i-i%3]]);
        }
        Need(r.ReadInt32()==0 && r.ReadInt32()==5772 && r.ReadInt32()==5772 &&
             r.ReadInt32()==5094 && stream.Position==stream.Length);
        RigidPiece Extract(int hand,int count,int triangles)
        {
            var remap=new Dictionary<int,int>();
            var mesh=new List<RigidPoint>(count);
            var tris=new List<int>(triangles*3);
            foreach(int id in indices)
            {
                if(owner[id]!=hand) continue;
                if(!remap.TryGetValue(id,out int index))
                {
                    index=mesh.Count;
                    remap.Add(id,index);mesh.Add(points[id]);
                }
                tris.Add(index);
            }
            Need(mesh.Count==count && tris.Count==triangles*3);
            return new(mesh.ToArray(),tris.ToArray());
        }
        Pistol=Extract(right,1068,944);
        Sword=Extract(left,762,754);
    }
}
