// Copyright (c) 2026 Demeisen. See LICENSE and component notices.
using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace Demeisen.F30.Rig;

// Decode only the validated, rigid F30 subset. No other pack, importer,
// reflection target or native codec is required on a player's machine.
internal static class HullReader
{
    internal static void Populate(Mesh mesh, Stream stream, Machine rig, Part part)
    {
        using var r = new BinaryReader(stream, Encoding.ASCII, true);
        Validate.Require(Encoding.ASCII.GetString(r.ReadBytes(8)) == "MKSKIN01", "Hull type");
        int n = r.ReadInt32(), count = r.ReadInt32(), joints = r.ReadInt32(), subs = r.ReadInt32();
        Validate.Require(n == part.Vertices && count == part.Triangles * 3 &&
            joints == rig.Joints && subs == part.IndexCounts.Length, "Hull header");
        var poses = new Matrix4x4[joints];
        for (int i = 0; i < joints; i++)
        {
            Validate.Require(Validate.Label(r) == "AIA_" + i, "Hull rig");
            var b = new Matrix4x4();
            for (int row = 0; row < 4; row++)
                for (int col = 0; col < 4; col++) b[row, col] = r.ReadSingle();
            poses[i] = b;
        }
        var positions = new Vector3[n];
        var normals = new Vector3[n];
        var uv = new Vector2[n];
        var weights = new BoneWeight[n];
        int bytes = checked(n * 56);
        var raw = r.ReadBytes(bytes);
        Validate.Require(raw.Length == bytes, "Hull vertices");
        var points = MemoryMarshal.Cast<byte, Vertex>(raw.AsSpan());
        for (int i = 0; i < n; i++)
        {
            ref readonly var v = ref points[i];
            positions[i] = new Vector3(v.P.X, v.P.Y, v.P.Z);
            normals[i] = new Vector3(v.Normal.X, v.Normal.Y, v.Normal.Z);
            uv[i] = new Vector2(v.Uv.X, v.Uv.Y);
            weights[i] = new BoneWeight { boneIndex0 = v.Joint, weight0 = 1 };
        }
        mesh.indexFormat = IndexFormat.UInt32;
        mesh.vertices = positions;
        mesh.normals = normals;
        mesh.uv = uv;
        mesh.bindposes = poses;
        mesh.boneWeights = weights;
        mesh.subMeshCount = subs;
        int at = 0;
        for (int i = 0; i < subs; i++)
        {
            int wanted = part.IndexCounts[i];
            var indices = new int[wanted];
            var span = MemoryMarshal.AsBytes(indices.AsSpan());
            while (span.Length > 0)
            {
                int got = stream.Read(span);
                if (got == 0) throw new EndOfStreamException("Hull indices");
                span = span.Slice(got);
            }
            mesh.SetTriangles(indices, i, false);
            at += wanted;
        }
        Validate.Require(at == count && stream.Position + subs * 8 == stream.Length, "Hull submeshes");
    }
}
