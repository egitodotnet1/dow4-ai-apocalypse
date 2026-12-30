using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace Princeps.Transit;

// Independent of Unity to keep the offline projection and the live one identical.
internal sealed class Landscape
{
    internal const string Key = "Sunreach.hzn";
    internal readonly Vector3[] Position, Normal;
    internal readonly Vector2[] Uv;
    internal readonly int[][] Strata = new int[3][];
    readonly short[] heights = new short[257*257];

    internal Landscape(Stream input)
    {
        using var raw = new ZLibStream(input,CompressionMode.Decompress);
        using var r = new BinaryReader(raw,Encoding.UTF8,true);
        if (Encoding.ASCII.GetString(r.ReadBytes(8))!="AIAHZN01")
            throw new InvalidDataException("Expected Sunreach horizon");
        int count = r.ReadInt32();
        if (count<3 || count>65000) throw new InvalidDataException("Horizon vertex count");
        int sum = 0;
        for (int k=0;k<Strata.Length;k++)
        {
            int n = r.ReadInt32();
            if (n<1 || n>84000 || (sum+=n)>84000) throw new InvalidDataException("Horizon faces");
            Strata[k] = new int[3*n];
        }
        Position = new Vector3[count];
        Normal = new Vector3[count];
        Uv = new Vector2[count];
        var data = new byte[count*32];
        Fill(raw,data);
        var values = MemoryMarshal.Cast<byte,float>(data);
        for (int i=0,j=0;i<count;i++,j+=8)
        {
            var p = new Vector3(values[j],values[j+1],values[j+2]);
            var normal = new Vector3(values[j+3],values[j+4],values[j+5]);
            var uv = new Vector2(values[j+6],values[j+7]);
            if (!(p.LengthSquared()<144000000 && Math.Abs(normal.LengthSquared()-1)<.002f &&
                uv.LengthSquared()<200000)) throw new InvalidDataException("Corrupt horizon vertex");
            Position[i]=p;
            Normal[i]=normal;
            Uv[i]=uv;
        }
        foreach (var block in Strata)
        {
            var packed = new byte[block.Length*2];
            Fill(raw,packed);
            var ix = MemoryMarshal.Cast<byte,ushort>(packed);
            for (int j=0;j<ix.Length;j++)
            {
                if (ix[j]>=count) throw new InvalidDataException("Horizon index");
                block[j]=ix[j];
            }
        }
        Fill(raw,MemoryMarshal.AsBytes(heights.AsSpan()));
        if (raw.ReadByte()!=-1) throw new InvalidDataException("Excess terrain data");
    }

    static void Fill(Stream stream,Span<byte> target)
    {
        while (!target.IsEmpty)
        {
            int n = stream.Read(target);
            if (n<=0) throw new EndOfStreamException("Horizon");
            target=target[n..];
        }
    }

    // This is a camera / aircraft clearance aid. Combat and land navigation
    // continue to use the real Sunreach surface with no additional colliders.
    internal float VisualFloor(float x,float z)
    {
        int i = Math.Clamp((int)((x+1280)*.1f),0,255);
        int k = 257*Math.Clamp((int)((z+1280)*.1f),0,255)+i;
        return Math.Max(Math.Max(heights[k],heights[k+1]),Math.Max(heights[k+257],heights[k+258]))*.125f;
    }

    // Remap distance, retaining each ray's exact angle from the eye. A single
    // continuous derivative at the join prevents a moving ring at the transition.
    // Only the visual shell participates. Native camera planes are never written.
    internal void Project(Vector3 eye,float far,Span<Vector3> output)
    {
        float knee = MathF.Min(1340,far*.8375f);
        // Check87 and Check88 both change distant surface treatment at
        // 0.95 of forward clip depth (1520 m with the 1600 m lens).
        // Bound radial distance, so no yaw, roll or pitch crosses that plane.
        // Keep 2.5 percent slack for camera motion between mesh uploads.
        float span = .925f*far-knee;
        float square = knee*knee;
        for (int i=0;i<Position.Length;i++)
        {
            var p = Position[i];
            var delta = p-eye;
            float length2 = delta.LengthSquared();
            if (length2<=square) { output[i] = p; continue; }
            float d = MathF.Sqrt(length2);
            float excess = d-knee;
            float projected = knee + span*excess/(span+excess);
            output[i]=eye+delta*(projected/d);
        }
    }
}
