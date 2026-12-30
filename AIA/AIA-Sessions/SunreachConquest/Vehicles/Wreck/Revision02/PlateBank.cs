using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace Princeps.Transit;

// Baked cuts from the same two passive .kit skins. No file naming or native
// mesh access in this reader. Discard the mesh payload after construction.
internal sealed class PlateBank
{
    internal const int Limit=32;
    internal readonly struct Panel
    {
        internal readonly int Parent;
        internal readonly Vector3 Centre,Low,High;
        internal readonly float Area;
        internal readonly Vector3[] Footprint;
        internal Panel(int parent,Vector3 centre,Vector3 low,Vector3 high,float area,Vector3[] footprint)
        {
            Parent=parent;Centre=centre;Low=low;High=high;Area=area;Footprint=footprint;
        }
    }
    internal interface IView
    {
        void Plate(int slot,int parent,int groups,ReadOnlySpan<float> coordinates);
        void Faces(int slot,int group,int material,int[] indices);
        void Ready(int slot);
    }
    internal readonly Panel[] Parts;
    internal readonly Vector3[][] Skin=new Vector3[Breakup.Capacity][];
    internal readonly Vector3[][] Rim=new Vector3[Breakup.Count][];
    internal int Points {get;private set;}
    internal int Faces {get;private set;}
    internal int Vertices {get;private set;}
    internal int Batches {get;private set;}
    static void Check(bool yes){if(!yes)throw new InvalidDataException("Armour plate bank");}
    static Vector3 Pos(BinaryReader r)
    {
        var p=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
        Check(p.LengthSquared()<361);
        return p;
    }
    internal PlateBank(Stream file,bool ork,IView mesh)
    {
        using var z=new ZLibStream(file,CompressionMode.Decompress,true);
        using var r=new BinaryReader(z,Encoding.ASCII,true);
        Check(Encoding.ASCII.GetString(r.ReadBytes(8))=="CUTPLT03"&&r.ReadInt32()==(ork?1:0));
        int count=r.ReadInt32();
        Check(count is >=12 and <=Limit);
        Parts=new Panel[count];
        int dozer=0;
        for(int i=0;i<count;i++)
        {
            int slot=i+Breakup.Count;
            int parent=r.ReadInt32(),vertices=r.ReadInt32(),groups=r.ReadInt32(),support=r.ReadInt32();
            Check((parent==0||ork&&parent==13)&&vertices is >=3 and <=16000&&
                  groups is >=2 and <=6&&support is >=1 and <=48);
            if(parent==13)dozer++;
            Vertices+=vertices;
            Batches+=groups;
            Check(Vertices<=96000&&Batches<=164);
            var centre=Pos(r);
            var lo=Pos(r);
            var hi=Pos(r);
            float area=r.ReadSingle();
            Check(area is >0 and <240&&Vector3.Max(centre,lo)==centre&&Vector3.Min(centre,hi)==centre);
            var points=new Vector3[support];
            for(int j=0;j<support;j++)points[j]=Pos(r)-centre;
            Parts[i]=new Panel(parent,centre,lo,hi,area,points);
            var data=MemoryMarshal.Cast<byte,float>(r.ReadBytes(vertices*32).AsSpan());
            Check(data.Length==8*vertices);
            int unique=0;
            var prior=new Vector3(float.PositiveInfinity);
            for(int j=0;j<data.Length;j+=8)
            {
                var p=new Vector3(data[j],data[j+1],data[j+2]);
                if(prior!=p){++unique;prior=p;}
                var v=new Vector3(data[j+3],data[j+4],data[j+5]);
                Check(p.LengthSquared()<361&&Vector3.Max(p,lo)==p&&Vector3.Min(p,hi)==p&&
                      v.LengthSquared() is >.86f and <1.14f&&MathF.Abs(data[j+6])+MathF.Abs(data[j+7])<128);
            }
            // The baker sorts vertices by position. Collapse duplicate UV
            // and hard-normal seams before making the one-time rest query.
            var exact=Skin[slot]=new Vector3[unique];
            Points+=unique;
            int used=0;
            for(int j=0;j<data.Length;j+=8)
            {
                var p=new Vector3(data[j],data[j+1],data[j+2]);
                if(used==0||exact[used-1]!=p)exact[used++]=p;
            }
            mesh?.Plate(slot,parent,groups,data);
            int last=-1;
            for(int j=0;j<groups;j++)
            {
                int material=r.ReadInt32(),n=r.ReadInt32();
                Check((j==groups-1?material==-1:material>last&&material<(ork?(parent==13?1:3):5))
                        &&n is >=3 and <=60000&&n%3==0);
                last=material;
                Faces+=n/3;
                Check(Faces<=52000);
                var src=MemoryMarshal.Cast<byte,ushort>(r.ReadBytes(n*2).AsSpan());
                Check(src.Length==n);
                var indices=mesh==null?null:new int[n];
                for(int k=0;k<n;k++)
                {
                    Check(src[k]<vertices);
                    if(indices!=null)indices[k]=src[k];
                }
                mesh?.Faces(slot,j,material,indices);
            }
            mesh?.Ready(slot);
        }
        Check(dozer==(ork?3:0));
        int joints=r.ReadInt32();
        Check(joints==(ork?10:9));
        for(int k=0;k<joints;k++)
        {
            int i=r.ReadInt32(),n=r.ReadInt32(),corners=r.ReadInt32();
            Check(i>0&&i<Breakup.Count&&i!=13&&Skin[i]==null&&n is >=3 and <=2000&&corners is >=1 and <=40);
            var v=Skin[i]=new Vector3[n];
            var rim=Rim[i]=new Vector3[corners];
            Points+=n;
            for(int j=0;j<n;j++)v[j]=Pos(r);
            for(int j=0;j<corners;j++)
            {
                int index=r.ReadUInt16();
                Check(index<n);
                rim[j]=v[index];
            }
        }
        Check(z.ReadByte()==-1);
    }
}
