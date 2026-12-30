using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public enum Weapon { Sniper, Lasgun, Plasma, Bolter, Blade, Vehicle, Native, Pistol, Dagger }

public readonly record struct Item(string Path,string Digest);
public sealed record Outfit(string Unit,Item File,Item[] Materials)
{
    public static Dictionary<string,Outfit> Read(string table,string pack)
    {
        var outfits=new Dictionary<string,Outfit>(StringComparer.Ordinal);
        var root=Path.GetFullPath(pack)+Path.DirectorySeparatorChar;
        foreach(var line in System.IO.File.ReadLines(table))
        {
            var row=line.Split('\t');
            if(row.Length!=7 && row.Length!=9) throw new InvalidDataException("Material slots");
            Item Part(int i)
            {
                var path=Path.GetFullPath(Path.Combine(root,row[i]));
                if(!path.StartsWith(root,StringComparison.OrdinalIgnoreCase) || row[i+1].Length!=64)
                    throw new InvalidDataException("Unverified slot");
                return new(path,row[i+1]);
            }
            Item[] textures=new Item[(row.Length-3)/2];
            for(int i=0;i<textures.Length;i++) textures[i]=Part(i*2+3);
            outfits.Add(row[0],new(row[0],Part(1),textures));
        }
        return outfits;
    }
}

public sealed partial class Model
{
    public int[][] Groups { get; }
    public int[][] FirstGroups { get; }
    public readonly Weapon WeaponType=Weapon.Sniper;
    public readonly string Identifier="unit_am_assassin";

    // Gloves have their own material immediately before the gun. Preserve the source texture order.
    public Item Texture(int subMesh,Outfit suit)
    {
        Check(subMesh>=0 && subMesh<=Groups.Length && subMesh!=GloveSlot);
        bool rifle=subMesh==Groups.Length;
        if(suit==null)
        {
            Check(Identifier=="unit_am_assassin");
            return rifle?new Item("Rifle.png",Stock):new Item("Body.png",Coat);
        }
        Check(Identifier==suit.Unit && suit.Materials.Length==Groups.Length+(Fingers?0:1));
        return suit.Materials[rifle?suit.Materials.Length-1:subMesh];
    }

    // The Guard lasgun carries a fixed bayonet. The actual bore ends before its point.
    public static Vector3 Tip(Weapon type)=>type switch
    {
        Weapon.Lasgun=>new(-.004f,.074f,.852f),
        Weapon.Bolter=>Bolt.Tip,
        Weapon.Plasma=>new(-.003f,.093f,.842f),
        _=>Axis
    };
    public static float Clearance(Weapon type)=>type==Weapon.Lasgun?1.06f:Tip(type).Z;

    public Model(Model wearer,Model donor)
    {
        Identifier=wearer.Identifier;
        GloveSlot=wearer.GloveSlot;
        WeaponType=donor.WeaponType;
        Array.Copy(wearer.Labels,Labels,Labels.Length);
        Array.Copy(wearer.Pivot,Pivot,Pivot.Length);
        Groups=wearer.Groups;FirstGroups=wearer.FirstGroups;
        Whole=wearer.Whole;View=wearer.View;
        var mesh=new List<Vertex>(wearer.Mesh);
        var shifted=new Dictionary<int,int>();
        Gun=new int[donor.Gun.Length];
        for(int i=0;i<Gun.Length;i++)
        {
            int raw=donor.Gun[i];
            if(!shifted.TryGetValue(raw,out int placed))
            {
                var p=donor.Mesh[raw];
                for(int j=0;j<4;j++) if(p.Weights[j]>0) Check(p.Bones[j] is Trigger or Sling);
                placed=mesh.Count;
                mesh.Add(p);
                shifted.Add(raw,placed);
            }
            Gun[i]=placed;
        }
        Mesh=mesh.ToArray();
    }

    public Model(Model original,Outfit kit)
    {
        Identifier=kit.Unit;
        WeaponType=kit.Unit=="unit_am_guardsmen_specialweapons"?Weapon.Plasma:Weapon.Lasgun;
        using var stream=new MemoryStream(Pinned(kit.File.Path,kit.File.Digest),false);
        using var r=new BinaryReader(stream,Encoding.UTF8);
        Check(new string(r.ReadChars(8))=="MKSKIN01");
        int points=r.ReadInt32(),count=r.ReadInt32(),bones=r.ReadInt32(),slots=r.ReadInt32();
        Check(points>3000 && points<6000 && count>=3000 && count<24000 && bones==81 &&
              slots==kit.Materials.Length && (slots==2 || slots==3));
        const float scale=.956f;
        int[] rebind=new int[bones];
        Array.Copy(original.Labels,Labels,Labels.Length);
        for(int i=0;i<bones;i++)
        {
            string name=Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16()));
            float F()=>r.ReadSingle();
            var inv=Matrix4x4.Transpose(new(F(),F(),F(),F(), F(),F(),F(),F(), F(),F(),F(),F(), F(),F(),F(),F()));
            Check(Matrix4x4.Invert(inv,out var bind));
            int joint=rebind[i]=Array.IndexOf(Labels,name);
            if(joint>=0) Pivot[joint]=bind.Translation*scale;
        }
        Check(Pivot[12].Y>.89f && Pivot[12].Y<1.1f && Pivot[105].Y>.85f && Pivot[5].Y>1.48f);
        var grip=new Vector3(.33f,1.254f,.489f);
        Mesh=new Vertex[points];
        bool[] inRifle=new bool[points];
        for(int i=0;i<points;i++)
        {
            Vector3 V()=>new(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
            var p=V(); var normal=V();
            var uv=new Vector2(r.ReadSingle(),r.ReadSingle());
            int[] j={r.ReadUInt16(),r.ReadUInt16(),r.ReadUInt16(),r.ReadUInt16()};
            float[] w={r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle()};
            int max=0;
            for(int k=0;k<4;k++)
            {
                Check(j[k]<bones && w[k]>=0 && w[k]<=1);
                j[k]=w[k]>0?rebind[j[k]]:0;
                Check(j[k]>=0);
                if(w[k]>w[max]) max=k;
            }
            (j[0],j[max])=(j[max],j[0]); (w[0],w[max])=(w[max],w[0]);
            Check(Math.Abs(w[0]+w[1]+w[2]+w[3]-1)<.0001f);
            inRifle[i]=j[0]==Trigger;
            for(int k=0;k<4;k++) if(w[k]>0) Check((j[k]==Trigger)==inRifle[i]);
            p=inRifle[i]?(p-grip)*.832f:p*scale;
            Mesh[i]=new(p,normal,uv,j,w);
        }
        int[] indices=new int[count];
        for(int i=0;i<count;i++) { indices[i]=r.ReadInt32(); Check(indices[i]>=0 && indices[i]<points); }
        Groups=new int[slots-1][];
        FirstGroups=new int[slots-1][];
        int cursor=0;
        List<int> body=new(),eyes=new();
        for(int k=0;k<slots;k++)
        {
            int start=r.ReadInt32(),length=r.ReadInt32();
            Check(start==cursor && start+length<=count && length>0 && length%3==0);
            cursor+=length;
            var group=indices[start..cursor];
            foreach(int i in group) Check(inRifle[i]==(k==slots-1));
            if(k==slots-1) { Gun=group; break; }
            List<int> crop=new();
            for(int j=0;j<length;j+=3)
            {
                bool hide=false;
                for(int l=0;l<3;l++)
                {
                    var v=Mesh[group[j+l]];
                    if(v.Bones[0]==5 || (v.Bones[0]==3 && v.Point.Y>1.412f)) hide=true;
                }
                if(!hide) { crop.Add(group[j]); crop.Add(group[j+1]); crop.Add(group[j+2]); }
            }
            Groups[k]=group;
            FirstGroups[k]=crop.ToArray();
            body.AddRange(group); eyes.AddRange(crop);
        }
        Whole=body.ToArray(); View=eyes.ToArray();
        Check(cursor==count && Whole.Length>1800 && View.Length>1200 && Gun.Length>1500 && stream.Position==stream.Length);
    }
}
