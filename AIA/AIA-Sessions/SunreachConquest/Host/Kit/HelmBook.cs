using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Princeps.Transit;

// Worker-readable fit recipe. No control set, camera or native unit is stored.
// Verify the exact silhouette, topology and rig before constructing a fresh
// presentation. A missing fit leaves the user's existing view in charge.
internal sealed class HelmBook
{
    internal const string Key="Helm.rig";
    internal const int Size=112830,Interior=415245,Count=15;
    internal const string Digest="6F30D93C8412ADD9999952945E7D423D5571B7A8C054A51AF92D7652485B1BB7";

    internal sealed record Wear(SeatMotion Motion,Vector3[] Vertices,int[] Cockpit,int[] Exterior);

    sealed class Profile
    {
        internal readonly string Id;
        internal readonly HelmCrew Family;
        readonly int count,triangles,inner,outer;
        readonly byte[] source,position,index;
        readonly string[] names;
        readonly Vector3[] rest,replacement;
        readonly ushort[] changed,extra;
        readonly byte[] policy;

        internal Profile(BinaryReader r)
        {
            Id=r.ReadString();
            Family=(HelmCrew)r.ReadInt32();
            count=r.ReadInt32();triangles=r.ReadInt32();
            int n=r.ReadInt32(),m=r.ReadInt32(),h=r.ReadInt32();
            Need(Id.Length is >0 and <100 && (uint)Family<3 && count is >1000 and <65536 &&
                triangles is >800 and <100000 && n is >0 and <=130 &&
                m>0 && m<count/2 && h is >=0 and <20000 && (h>0)==(Family==HelmCrew.Native));
            source=Read(r,32);position=Read(r,32);index=Read(r,32);
            names=new string[n];rest=new Vector3[n];
            for(int j=0;j<n;j++)
            {
                var label=r.ReadString();
                Need(label.Length>0&&label.Length<120);
                names[j]=label;rest[j]=V(r);
            }
            _=new SeatMotion(Family,rest,names);
            changed=new ushort[m];replacement=new Vector3[m];
            for(int j=0;j<m;j++)
            {
                changed[j]=r.ReadUInt16();
                replacement[j]=V(r);
                Need(changed[j]<count&&(j==0||changed[j]>changed[j-1])&&replacement[j].LengthSquared()<32);
            }
            policy=Read(r,triangles);
            foreach(byte k in policy)
            {
                Need(k<=2);
                if(k==2)inner+=3;
                if(k>=1)outer+=3;
            }
            Need(inner>0&&outer>=inner);
            extra=new ushort[h*3];outer+=extra.Length;
            for(int i=0;i<extra.Length;i++){extra[i]=r.ReadUInt16();Need(extra[i]<count);}
            Need(outer>inner);
        }
        static bool Match<T>(T[] values,byte[] reference) where T:unmanaged
        {
            Span<byte> hash=stackalloc byte[32];
            SHA256.HashData(MemoryMarshal.AsBytes(values.AsSpan()),hash);
            return hash.SequenceEqual(reference);
        }
        internal Wear Bind(HelmCrew kind,string pin,Vector3[] xyz,int[] faces)
        {
            if(kind!=Family||xyz?.Length!=count||faces?.Length!=3*triangles||
                (kind==HelmCrew.Native&&!string.Equals(Convert.ToHexString(source),pin,StringComparison.OrdinalIgnoreCase))||
                !Match(xyz,position)||!Match(faces,index))return null;
            var p=(Vector3[])xyz.Clone();
            for(int j=0;j<changed.Length;j++)p[changed[j]]=replacement[j];
            var inside=new int[inner];var outside=new int[outer];
            int a=0,b=0;
            for(int j=0;j<triangles;j++)
            {
                var k=policy[j];
                if(k==0)continue;
                for(int w=0;w<3;w++)
                {
                    int v=faces[3*j+w];
                    if(k==2)inside[a++]=v;
                    outside[b++]=v;
                }
            }
            foreach(ushort q in extra)outside[b++]=q;
            Need(a==inside.Length&&b==outside.Length);
            return new(new SeatMotion(Family,rest,names),p,inside,outside);
        }
    }
    static void Need(bool pass){if(!pass)throw new InvalidDataException("Pilot fit");}
    static Vector3 V(BinaryReader r)=>new(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
    static byte[] Read(BinaryReader r,int size)
    {
        var bytes=r.ReadBytes(size);
        Need(bytes.Length==size);
        return bytes;
    }
    readonly Profile[] profiles=new Profile[Count];
    internal HelmBook(Func<string,Stream> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        using var file=open(Key);
        Need(BitConverter.IsLittleEndian && file!=null && file.CanRead &&
            (!file.CanSeek||file.Length-file.Position==Size));
        using var r=new BinaryReader(file,Encoding.UTF8,true);
        var raw=Read(r,Size);
        Need(file.ReadByte()==-1&&Convert.ToHexString(SHA256.HashData(raw))==Digest&&
            Encoding.ASCII.GetString(raw,0,8)=="HELMSE01"&&BitConverter.ToInt32(raw,8)==Count&&
            BitConverter.ToInt32(raw,12)==Interior);
        using var source=new MemoryStream(raw,16,Size-16,false);
        using var body=new ZLibStream(source,CompressionMode.Decompress);
        using var input=new BinaryReader(body);
        for(int i=0;i<profiles.Length;i++)
        {
            profiles[i]=new Profile(input);
            for(int j=0;j<i;j++)Need(profiles[i].Id!=profiles[j].Id);
        }
        Need(body.ReadByte()==-1);
    }
    internal Wear Bind(string id,HelmCrew family,Vector3[] positions,int[] triangles,string nativePin=null)
    {
        foreach(var p in profiles)
            if(string.Equals(id,p.Id,StringComparison.Ordinal))return p.Bind(family,nativePin,positions,triangles);
        return null;
    }
    internal static HelmBook Optional(Func<string,Stream> open)
    {
        if(open==null)return null;
        try{return new HelmBook(open);}
        catch(Exception e)when(e is not OutOfMemoryException){return null;}
    }
}
