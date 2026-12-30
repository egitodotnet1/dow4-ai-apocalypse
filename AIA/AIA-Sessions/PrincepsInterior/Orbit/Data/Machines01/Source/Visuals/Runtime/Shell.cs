using System;
using System.Text;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Princeps.Transit;

// All data is in the local rest frame. Axle or landing skid midpoint is zero.
// The loader has explicit budgets even if a host supplies a corrupted stream.
internal static class Shell
{
    internal interface IBuilder
    {
        void Texture(int id,int width,int height,bool linear,int levels,byte[] blocks);
        void Surface(int id,int pigment,int normal,int belt);
        void Begin(int joint,Vector3[] positions,Vector3[] normals,Vector2[] uv,int sections);
        void Batch(int joint,int index,int material,int[] faces);
        void End(int joint);
    }

    internal static int LevelBytes(int w,int h) => Math.Max(1,w/4)*Math.Max(1,h/4)*8;

    static bool Side(int x) => x>=4 && x<=2048 && (x&(x-1))==0;

    static byte[] Get(BinaryReader data,int size)
    {
        byte[] buffer=data.ReadBytes(size);
        if (buffer.Length!=size) throw new EndOfStreamException("Vehicle data");
        return buffer;
    }

    static void Check(bool yes,string context)
    {
        if (!yes) throw new InvalidDataException(context);
    }

    internal static void Read(Stream stream,int kind,IBuilder build)
    {
        using var z=new ZLibStream(stream,CompressionMode.Decompress,true);
        using var r=new BinaryReader(z,Encoding.UTF8,true);
        Check(Encoding.ASCII.GetString(Get(r,8))=="AIAKIT04" && r.ReadInt32()==kind,"Vehicle header");
        int maps=r.ReadInt32(),mats=r.ReadInt32(),groups=r.ReadInt32();
        Check(maps is >=1 and <=16 && mats is >=1 and <=18 && groups is >=1 and <=34,"Vehicle group count");
        int bytes=0,verts=0,triangles=0,draws=0;
        var chroma=new bool[maps];
        for (int i=0;i<maps;i++)
        {
            int w=r.ReadInt32(),h=r.ReadInt32(),linear=r.ReadInt32(),mips=r.ReadInt32(),size=r.ReadInt32();
            Check(Side(w) && Side(h) && linear is 0 or 1,"Vehicle map format");
            int length=0,count=0;
            for (int x=w,y=h;;x=Math.Max(1,x/2),y=Math.Max(1,y/2))
            {
                length+=LevelBytes(x,y);
                count++;
                if (x==1 && y==1) break;
            }
            Check(size==length && mips==count && (bytes+=length)<=16000000,"Vehicle mip chain");
            chroma[i]=linear==0;
            build.Texture(i,w,h,linear==1,mips,Get(r,size));
        }
        for (int i=0;i<mats;i++)
        {
            int a=r.ReadInt32(),n=r.ReadInt32(),belt=r.ReadInt32();
            Check(a>=0 && a<maps && chroma[a] && (n==-1 || n>=0 && n<maps && !chroma[n])
                  && belt is >=-2 and <=2,"Vehicle surface");
            build.Surface(i,a,n,belt);
        }
        long seen=0;
        for (int i=0;i<groups;i++)
        {
            int id=r.ReadInt32(),n=r.ReadInt32(),count=r.ReadInt32();
            Check(id is >=0 and <34 && (seen&(1L<<id))==0,"Duplicate vehicle node");
            seen|=1L<<id;
            Check(n is >=3 and <=65535 && (verts+=n)<=140000 && count>0 && count<=mats
                  && (draws+=count)<=74,"Vehicle geometry budget");
            var positions=new Vector3[n];
            var normals=new Vector3[n];
            var uv=new Vector2[n];
            var src=MemoryMarshal.Cast<byte,float>(Get(r,n*32));
            for (int v=0,j=0;v<n;v++,j+=8)
            {
                positions[v]=new(src[j],src[j+1],src[j+2]);
                normals[v]=new(src[j+3],src[j+4],src[j+5]);
                uv[v]=new(src[j+6],src[j+7]);
                Check(positions[v].LengthSquared()<1300 && uv[v].LengthSquared()<162
                    && Math.Abs(normals[v].LengthSquared()-1)<.004f,"Invalid vehicle vertex");
            }
            build.Begin(id,positions,normals,uv,count);
            for (int section=0;section<count;section++)
            {
                int material=r.ReadInt32(),t=r.ReadInt32();
                Check(material>=0 && material<mats && t is >=1 and <=100000
                    && (triangles+=t)<=180000,"Vehicle indices");
                var ix=MemoryMarshal.Cast<byte,ushort>(Get(r,6*t));
                int[] face=new int[t*3];
                for (int j=0;j<face.Length;j++)
                {
                    Check(ix[j]<n,"Vehicle triangle");
                    face[j]=ix[j];
                }
                build.Batch(id,section,material,face);
            }
            build.End(id);
        }
        Check((seen&1)!=0 && z.ReadByte()==-1,"Missing hull or trailing data");
    }
}
