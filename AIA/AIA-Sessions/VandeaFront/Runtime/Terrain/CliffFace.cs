// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace NorthVandea;

// A different sampling of exactly the same triangles. Only an intact private
// chart and colour pair can replace the planar ground. No navigation changes.
internal sealed class CliffFace {
    const int N=SnowSector.N, Side=SnowSector.Side;
    readonly Vector2[] uv;
    internal const float Repeats=246.75f;
    internal const int MaskSize=5592404, AlbedoSize=44739264, ChartSize=48+N*N*8;
    internal static bool Equal(byte[] a,int length,string expected)=>
        a!=null && a.Length==length && Convert.ToHexString(SHA256.HashData(a))==expected;
    internal static bool Matches(string entry,string layout,byte[] tile,byte[] mask)=>
        entry==Survey.Map && layout==Survey.Geometry && Equal(tile,22369620,AlpinePin.Tile)
        && Equal(mask,MaskSize,AlpinePin.Mask);
    internal static byte[] Bytes(string directory,string file,int length) {
        string path=Path.Combine(directory,file);
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,8192,FileOptions.SequentialScan);
        if(stream.Length!=length)throw new InvalidDataException("Size of "+file);
        var bytes=new byte[length];
        int at=0;
        while(at<length){
            int got=stream.Read(bytes,at,length-at);
            if(got==0)throw new EndOfStreamException(file);
            at+=got;
        }
        return bytes;
    }
    internal static CliffFace Load(string entry,string layout,string directory,out byte[] paint) {
        paint=null;
        if(entry!=Survey.Map||layout!=Survey.Geometry||!File.Exists(Path.Combine(directory,"Contours.bin")))return null;
        var chart=Bytes(directory,"Contours.bin",ChartSize);
        if(!ValidChart(chart))throw new InvalidDataException("Contours from a different survey");
        var data=Bytes(directory,"Alpine.dxt",AlbedoSize);
        if(!ValidInk(data))throw new InvalidDataException("Albedo from a different survey");
        paint=data;
        return new CliffFace(chart);
    }
    internal static bool ValidInk(byte[] data)=>Equal(data,AlbedoSize,AlpinePin.Ink)&&
        BitConverter.ToInt32(data,0)==0x44414941&&BitConverter.ToInt32(data,4)==8192;
    internal static bool ValidChart(byte[] chart)=>BitConverter.IsLittleEndian&&Equal(chart,ChartSize,AlpinePin.Chart)&&
        Encoding.ASCII.GetString(chart,0,8)=="NVCLIFT1"&&BitConverter.ToInt32(chart,8)==N&&
        BitConverter.ToSingle(chart,12)==Repeats&&
        string.Equals(Convert.ToHexString(chart.AsSpan(16,32)),Edition.Ground,StringComparison.OrdinalIgnoreCase);
    CliffFace(byte[] bytes){
        uv=new Vector2[N*N];
        for(int i=0,p=48;i<uv.Length;i++,p+=8){
            uv[i]=new Vector2(BitConverter.ToSingle(bytes,p),BitConverter.ToSingle(bytes,p+4));
        }
    }

    // The tangent runs along the new U isoline of constant V. Its slope
    // follows the same normal as the daylight model even on very sharp ridges.
    internal void Apply(int east,int south,SnowSector.Sample[] samples) {
        if((uint)east>=SnowSector.Cuts||(uint)south>=SnowSector.Cuts||samples==null||samples.Length!=SnowSector.Count)
            throw new ArgumentException("Chart bounds");
        int index=0;
        for(int i=0;i<Side;i++){
            int x=east*SnowSector.Cells+i;
            int l=Math.Max(0,x-1),r=Math.Min(x+1,N-1);
            for(int j=0;j<Side;j++,index++){
                int z=south*SnowSector.Cells+j;
                int b=Math.Max(0,z-1),a=Math.Min(z+1,N-1);
                // Map z increases toward the south, engine world Z to the north.
                float dx=(uv[r*N+z].Y-uv[l*N+z].Y)/(r-l);
                float dn=(uv[x*N+b].Y-uv[x*N+a].Y)/(a-b);
                ref var site=ref samples[index];
                var normal=site.Normal;
                var along=new Vector3(dn,(normal.Z*dx-normal.X*dn)/normal.Y,-dx);
                site=site with { UV=uv[x*N+z], Tangent=new Vector4(Vector3.Normalize(along),-1f) };
            }
        }
    }
}
