// Body coordinates in the cathedral rest frame. The only scale change happens at the carrier.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

public sealed class Footways
{
    public const float Scale=1.5f;
    public const float Stand=1.82f, Crouch=1.24f, Radius=.303f;
    public const float Shoulder=.432f;
    public readonly struct Site
    {
        public readonly short X,Z;
        public readonly int Surface,Next;
        public readonly float Level,Margin,Roof;
        public Vector3 Position=>new(X*Tick,Level,Z*Tick);
        public bool Able(float height)=>Roof*Scale>=height;
        internal Site(BinaryReader r,int previous,short x,short z)
        {
            X=x; Z=z; Next=previous;
            Surface=r.ReadInt32();
            Level=r.ReadSingle();
            float centre=r.ReadSingle();
            Margin=r.ReadSingle();
            Roof=MathF.Min(centre,r.ReadSingle());
            r.ReadInt32();
            if(!(Level>52 && Level<121 && float.IsFinite(Roof+Margin) &&
                Margin>=0 && Margin<=1 && Surface>=0 && Surface<200000))
                throw new InvalidDataException("Corrupt deck cell");
        }
    }
    const int Width=2101;
    const int Center=Width/2;
    public const int Grid=25;
    public const float Tick=1f/Grid;
    const float Rounding=.0001f;
    readonly int[] first=new int[Width*Width];
    readonly Site[] cells;
    public int Count=>cells.Length-1;
    public int RenderTriangles {get;}
    public int CoveredSamples {get;}
    public ref readonly Site this[int index]=>ref cells[index];

    public Footways(Stream compressed)
    {
        using var zip=new ZLibStream(compressed,CompressionMode.Decompress,true);
        using var r=new BinaryReader(new BufferedStream(zip,131072));
        if(r.ReadUInt32()!=0x32574150 || r.ReadInt32()!=Grid)
            throw new InvalidDataException("Deck signature");
        int n=r.ReadInt32();
        if(n<1 || n>8500000)throw new InvalidDataException("Deck span");
        RenderTriangles=r.ReadInt32();
        CoveredSamples=r.ReadInt32();
        cells=new Site[n+1];
        for(int i=1;i<=n;i++)
        {
            short x=r.ReadInt16(),z=r.ReadInt16();
            if(Math.Abs((int)x)>Center-2 || Math.Abs((int)z)>Center-2)
                throw new InvalidDataException("Deck coordinate");
            int k=Key(x,z);
            cells[i]=new(r,first[k],x,z);
            first[k]=i;
        }
        if(r.BaseStream.ReadByte()!=-1)throw new InvalidDataException("Trailing deck bytes");
    }

    static int Key(int x,int z)=>x+Center+(z+Center)*Width;
    public static int Pixel(float x)=>(int)MathF.Floor(x*Grid+.5f);

    public int Near(int x,int z,float y,float delta=.105f)
    {
        if(Math.Abs(x)>Center || Math.Abs(z)>Center)return 0;
        int found=0;
        for(int i=first[Key(x,z)];i!=0;i=cells[i].Next)
        {
            float d=MathF.Abs(cells[i].Level-y);
            if(d>delta)continue;
            delta=d;
            found=i;
        }
        return found;
    }

    public int Snap(Vector3 p,float distance=.48f,float height=Stand)
    {
        int n=(int)MathF.Ceiling(distance*Grid);
        float max=distance*distance;
        int sx=Pixel(p.X),sz=Pixel(p.Z),pick=0;
        for(int z=sz-n;z<=sz+n;z++)
        for(int x=sx-n;x<=sx+n;x++)
        {
            int id=Near(x,z,p.Y,distance);
            if(id==0 || !cells[id].Able(height))continue;
            float d=DistanceSquared(cells[id].Position,p);
            if(d>max)continue;
            pick=id;
            max=d;
        }
        return pick;
    }

    float Corner(int x,int z,float fallback)
    {
        int id=Near(x,z,fallback);
        return id==0?fallback:cells[id].Level;
    }

    public float Ground(Vector3 p,int id)
    {
        ref readonly Site site=ref cells[id];
        float x=p.X*Grid,z=p.Z*Grid;
        int a=(int)MathF.Floor(x),b=(int)MathF.Floor(z);
        x-=a;z-=b;
        float h=site.Level;
        return (1-z)*((1-x)*Corner(a,b,h)+x*Corner(a+1,b,h))+
                     z*((1-x)*Corner(a,b+1,h)+x*Corner(a+1,b+1,h));
    }

    public bool Enter(int i,int dx,int dz,float height,out int id)
    {
        ref readonly Site c=ref cells[i];
        id=Near(c.X+dx,c.Z+dz,c.Level,.058f);
        if(id==0 || !cells[id].Able(height))return false;
        if(dx==0 || dz==0)return true;
        int a=Near(c.X+dx,c.Z,c.Level,.058f);
        int b=Near(c.X,c.Z+dz,c.Level,.058f);
        return a>0 && b>0 && cells[a].Able(height) && cells[b].Able(height);
    }

    // Accept a tiny substep only when the adjacent cells also fit. This prevents diagonal corner cuts.
    public bool Step(ref Vector3 p,int at,float height,out int id)
    {
        ref readonly Site c=ref cells[at];
        int dx=Pixel(p.X)-c.X,dz=Pixel(p.Z)-c.Z;
        id=at;
        if(Math.Abs(dx)>1||Math.Abs(dz)>1)return false;
        if((dx!=0||dz!=0) && !Enter(at,dx,dz,height,out id))return false;
        p.Y=Ground(p,id);
        return MathF.Abs(p.Y-c.Level)<=.058f+Rounding;
    }

    public bool Straight(int a,int b,float height=Stand,float apron=0)
    {
        if(a==0||b==0)return false;
        Vector3 start=cells[a].Position,delta=cells[b].Position-start;
        int steps=Math.Max(1,(int)MathF.Ceiling(delta.Length()/(Tick*.41f)));
        int id=a;
        for(int j=1;j<=steps;j++)
        {
            Vector3 p=start+delta*(j/(float)steps);
            if(!Step(ref p,id,height,out int next) || cells[next].Margin+Rounding<apron)return false;
            id=next;
        }
        return id==b;
    }
}
