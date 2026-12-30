using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using static Princeps.Sunreach.Footways;

namespace Princeps.Sunreach;

// Distances along real, walkable floors. Each cell and diagonal uses all eight
// crew envelopes so a leader cannot guide an Ogryn into a human-sized passage.
internal sealed class Atlas
{
    internal const int Stations=7, Controls=5, Perches=4, Walks=Stations+Perches;
    internal const int Magic=0x31544241;
    internal static readonly string[] Names={"Scriptorium","Intakes","Upper nave","Armoury",
        "Relay room","Starboard berth ramp","Port berth ramp",
        "Starboard watch","Port watch","Starboard relief","Port relief"};
    internal static readonly (int x,int z)[] Directions={
        (1,0),(0,1),(-1,0),(0,-1),(1,1),(-1,1),(-1,-1),(1,-1)};
    internal readonly Footways Floor;
    internal readonly byte[] Fit;
    internal readonly ushort[][] Cost=new ushort[Walks][];
    internal readonly int[] At=new int[Walks];
    internal readonly Vector3[] Center=new Vector3[Walks];
    internal bool HasWatch=>At[Walks-1]!=0;
    internal const ushort Far=ushort.MaxValue;
    internal const float StepMetres=Scale*Tick/5;

    internal Atlas(Footways map,byte[] fits)
    {
        Floor=map;
        Fit=fits;
        if(fits.Length!=map.Count+1||fits[0]!=0)throw new InvalidDataException("Wrong site survey");
    }

    internal Atlas(Footways map,Stream stream)
    {
        Floor=map;
        using var zip=new ZLibStream(stream,CompressionMode.Decompress);
        using var r=new BinaryReader(zip);
        int n=map.Count+1;
        if(r.ReadInt32()!=Magic||r.ReadInt32()!=n)throw new InvalidDataException("Unexpected path table");
        int paths=r.ReadInt32();
        if(paths!=Stations&&paths!=Walks)throw new InvalidDataException("Unexpected station count");
        Fit=r.ReadBytes(n);
        if(Fit.Length!=n||Fit[0]!=0)throw new InvalidDataException("Truncated site masks");
        for(int i=0;i<paths;i++)
        {
            int id=At[i]=r.ReadInt32();
            if(id<1||id>=n||Fit[id]!=255)throw new InvalidDataException("Invalid target location");
            Center[i]=map[id].Position*Scale;
            Cost[i]=new ushort[n];
            var span=MemoryMarshal.AsBytes(Cost[i].AsSpan());
            while(!span.IsEmpty)
            {
                int read=zip.Read(span);
                if(read<=0)throw new EndOfStreamException();
                span=span.Slice(read);
            }
            if(Cost[i][id]!=0)throw new InvalidDataException("Lost target");
        }
        if(zip.ReadByte()>=0)throw new InvalidDataException("Trailing map bytes");
    }

    internal float Range(int point,int id)
    {
        int cost=Cost[point][id];
        return cost>=Far?float.PositiveInfinity:cost*StepMetres;
    }

    internal bool Adjacent(int id,int dx,int dz,out int j)
    {
        if(!Floor.Enter(id,dx,dz,Stand,out j)||Fit[j]!=255)return false;
        if(dx*dz==0)return true;
        ref readonly var p=ref Floor[id];
        return Fit[Floor.Near(p.X+dx,p.Z,p.Level,.058f)]==255 &&
               Fit[Floor.Near(p.X,p.Z+dz,p.Level,.058f)]==255;
    }

    internal int Pick(Vector3 physical,float distance=.56f)
    {
        var p=physical/Scale;
        float range=distance/Scale;
        int span=(int)MathF.Ceiling(range*Grid);
        int sx=Pixel(p.X),sz=Pixel(p.Z),best=0;
        float d2=range*range;
        for(int z=-span;z<=span;z++)
        for(int x=-span;x<=span;x++)
        {
            int i=Floor.Near(sx+x,sz+z,p.Y,range);
            if(Fit[i]!=255||Cost[0][i]==Far)continue;
            float d=Vector3.DistanceSquared(p,Floor[i].Position);
            if(d>d2)continue;
            best=i;d2=d;
        }
        return best;
    }

    internal int Next(int id,int target,Vector3 bias)
    {
        var field=Cost[target];
        if(field[id]==Far||field[id]==0)return 0;
        int best=0;
        float cost=float.MaxValue;
        for(int d=0;d<Directions.Length;d++)
        {
            var (x,z)=Directions[d];
            if(!Adjacent(id,x,z,out int j)||field[j]>=field[id])continue;
            float preference=Vector3.Dot(bias,new Vector3(x,0,z)*(d<4?1:.70710678f));
            float value=field[j]+(d<4?5:7)-.91f*preference;
            if(value>=cost)continue;
            best=j;cost=value;
        }
        return best;
    }
}
