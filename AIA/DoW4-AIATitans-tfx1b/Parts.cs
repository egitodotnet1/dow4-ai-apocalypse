using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UObject = UnityEngine.Object;
using MaterialList = Il2CppSystem.Collections.Generic.List<UnityEngine.Material>;

namespace AIATitans;

// The original renderer remains available to the asynchronous army painter.
// Share only the read-only split meshes. Every instance has its own pose,
// visibility state, material assignments and property blocks.
internal sealed class Parts : IDisposable
{
    readonly record struct CacheKey(string Marker, string Geometry, string Signature);
    static readonly Dictionary<CacheKey, Prepared> Cache = new();

    sealed class Piece
    {
        internal readonly string Name;
        internal readonly Vector3 Origin;
        internal int[] Slots;
        internal Vector3[] Points;
        internal Mesh Mesh;
        internal Piece(string name, Vector3 origin) { Name = name; Origin = origin; }
    }

    sealed class Prepared
    {
        internal readonly Piece[] Pieces;
        readonly int[] owner, localIndex;
        CacheKey key;
        int users;

        Prepared(ModelSpec spec)
        {
            var bases = spec.Bases;
            var counts = spec.Counts;
            if (bases.Length != counts.Length+1 || bases[0] != 0 || counts.Length == 0)
                throw new InvalidOperationException("Invalid Titan material table");
            for (int k = 0; k < counts.Length; k++)
                if (bases[k] >= bases[k+1] || counts[k] < 0 || counts[k] % 3 != 0)
                    throw new InvalidOperationException("Invalid Titan submesh size");

            owner = new int[bases[^1]];
            localIndex = new int[owner.Length];
            Pieces = new Piece[spec.Sections.Length+1];
            Pieces[0] = new Piece("body", Vector3.zero);
            var names = new HashSet<string>(StringComparer.Ordinal) { "body" };
            for (int i = 1; i < Pieces.Length; i++)
            {
                var s = spec.Sections[i-1];
                var p = s.Pivot;
                if (string.IsNullOrWhiteSpace(s.Name) || !names.Add(s.Name) || !float.IsFinite(p.LengthSquared()))
                    throw new InvalidOperationException("Invalid Titan pivot");
                Pieces[i] = new Piece(s.Name, new Vector3(p.X, p.Y, p.Z));
                foreach (var range in s.Ranges)
                {
                    if (range.Length != 3 || (uint)range[0] >= (uint)counts.Length)
                        throw new InvalidOperationException("Invalid Titan material range");
                    int k = range[0], first = range[1], end = range[2];
                    if (first < 0 || first >= end || end > bases[k+1] - bases[k])
                        throw new InvalidOperationException("Titan section outside its submesh");
                    for (int v = bases[k] + first; v < bases[k] + end; v++)
                    {
                        if (owner[v] != 0) throw new InvalidOperationException("Overlapping Titan sections");
                        owner[v] = i;
                    }
                }
            }
        }

        // A mesh name, pointer or position digest alone can match a different
        // UV layout, partition or pivot. Verify all of them on every attach.
        internal static Prepared Acquire(Mesh source, ModelSpec spec)
        {
            if (!source || !source.isReadable || source.vertexCount != spec.Bases[^1] ||
                source.subMeshCount != spec.Counts.Length)
                throw new InvalidOperationException("Unexpected Titan mesh layout");
            var candidate = new Prepared(spec);
            var vertices = source.vertices;
            var normals = source.normals;
            var uv = source.uv;
            var tangents = source.tangents;
            var colors = source.colors;
            int count = source.vertexCount;
            if (vertices.Length != count || normals.Length != count || uv.Length != count ||
                (tangents.Length != 0 && tangents.Length != count) || (colors.Length != 0 && colors.Length != count))
                throw new InvalidOperationException("Unexpected Titan vertex channels");

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(MemoryMarshal.AsBytes(vertices.AsSpan()));
            var triangles = new Il2CppStructArray<int>[source.subMeshCount];
            for (int k = 0; k < triangles.Length; k++)
            {
                var indices = triangles[k] = source.GetTriangles(k);
                if (indices.Length != spec.Counts[k]) throw new InvalidOperationException("Titan index count changed");
                hash.AppendData(MemoryMarshal.AsBytes(indices.AsSpan()));
            }
            string geometry = Convert.ToHexString(hash.GetHashAndReset());
            if (!string.Equals(geometry, spec.Geometry, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Titan geometry differs from its measured mesh");

            hash.AppendData(MemoryMarshal.AsBytes(spec.Bases.AsSpan()));
            hash.AppendData(MemoryMarshal.AsBytes(spec.Counts.AsSpan()));
            hash.AppendData(MemoryMarshal.AsBytes(candidate.owner.AsSpan()));
            foreach (var s in candidate.Pieces)
            {
                var name = Encoding.UTF8.GetBytes(s.Name);
                hash.AppendData(BitConverter.GetBytes(name.Length));
                hash.AppendData(name);
                hash.AppendData(MemoryMarshal.AsBytes(new[] { s.Origin }.AsSpan()));
            }
            hash.AppendData(MemoryMarshal.AsBytes(normals.AsSpan()));
            hash.AppendData(MemoryMarshal.AsBytes(uv.AsSpan()));
            hash.AppendData(BitConverter.GetBytes(tangents.Length));
            hash.AppendData(MemoryMarshal.AsBytes(tangents.AsSpan()));
            hash.AppendData(MemoryMarshal.AsBytes(colors.AsSpan()));
            var id = candidate.key = new CacheKey(spec.Marker, geometry, Convert.ToHexString(hash.GetHashAndReset()));
            if (Cache.TryGetValue(id, out var prior) && Array.TrueForAll(prior.Pieces, s => s.Mesh))
            {
                prior.users++;
                return prior;
            }

            try
            {
                candidate.Split(spec, source, triangles, vertices, normals, uv, tangents, colors);
                candidate.users = 1;
                Cache[id] = candidate;
                return candidate;
            }
            catch { candidate.Destroy(); throw; }
            finally
            {
                GC.KeepAlive(vertices);
                GC.KeepAlive(normals);
                GC.KeepAlive(uv);
                GC.KeepAlive(tangents);
                GC.KeepAlive(colors);
                GC.KeepAlive(triangles);
            }
        }

        internal Vector3 Rim(int part, int vertex)
        {
            if ((uint)vertex >= (uint)owner.Length || owner[vertex] != part || localIndex[vertex] < 0)
                throw new ArgumentOutOfRangeException(nameof(vertex), "Vertex is not drawn by this Titan section");
            return Pieces[part].Points[localIndex[vertex]] + Pieces[part].Origin;
        }

        static T[] Select<T>(Il2CppStructArray<T> attribute, List<int> indices) where T : unmanaged
        {
            var src = attribute.AsSpan();
            var target = new T[indices.Count];
            for (int i = 0; i < target.Length; i++) target[i] = src[indices[i]];
            return target;
        }

        // Map each drawn vertex once, retaining original winding and UV seams.
        // Compact each pivot to one mesh, even across multiple material slots.
        void Split(ModelSpec spec, Mesh source, Il2CppStructArray<int>[] triangles,
                   Il2CppStructArray<Vector3> vertices, Il2CppStructArray<Vector3> normals,
                   Il2CppStructArray<Vector2> uv, Il2CppStructArray<Vector4> tangents,
                   Il2CppStructArray<Color> colors)
        {
            var ids = new List<int>[Pieces.Length];
            var faces = new List<int>[Pieces.Length,triangles.Length];
            for (int i = 0; i < Pieces.Length; i++) ids[i] = new List<int>();
            Array.Fill(localIndex, -1);
            for (int k = 0; k < triangles.Length; k++)
            {
                var a = triangles[k].AsSpan();
                for (int t = 0; t < a.Length; t += 3)
                {
                    int i = -1;
                    for (int j = t; j < t+3; j++)
                    {
                        int v = a[j];
                        if (v < spec.Bases[k] || v >= spec.Bases[k+1])
                            throw new InvalidOperationException("Titan index outside its material");
                        if (j == t) i = owner[v];
                        if (i != owner[v])
                            throw new InvalidOperationException("Titan triangle crosses moving sections");
                        if (localIndex[v] < 0)
                        {
                            localIndex[v] = ids[i].Count;
                            ids[i].Add(v);
                        }
                        (faces[i,k] ??= new List<int>()).Add(localIndex[v]);
                    }
                }
            }
            for (int i = 0; i < Pieces.Length; i++)
            {
                var s = Pieces[i];
                var selection = ids[i];
                if (selection.Count == 0) throw new InvalidOperationException("Empty Titan section " + s.Name);
                var slots = new List<int>();
                for (int k = 0; k < triangles.Length; k++)
                    if (faces[i,k] != null) slots.Add(k);
                s.Slots = slots.ToArray();
                var mesh = s.Mesh = new Mesh();
                mesh.name = "UAPort Titan mesh " + s.Name;
                mesh.indexFormat = source.indexFormat;
                s.Points = Select(vertices, selection);
                for (int n = 0; n < s.Points.Length; n++) s.Points[n] -= s.Origin;
                mesh.vertices = s.Points;
                mesh.normals = Select(normals, selection);
                mesh.uv = Select(uv, selection);
                if (tangents.Length > 0) mesh.tangents = Select(tangents, selection);
                if (colors.Length > 0) mesh.colors = Select(colors, selection);
                mesh.subMeshCount = slots.Count;
                for (int k = 0; k < slots.Count; k++)
                    mesh.SetTriangles(new Il2CppStructArray<int>(faces[i, slots[k]].ToArray()), k, k == slots.Count - 1);
            }
        }

        internal void Release()
        {
            if (--users != 0) return;
            if (Cache.TryGetValue(key, out var entry) && ReferenceEquals(entry, this))
                Cache.Remove(key);
            Destroy();
        }

        void Destroy()
        {
            foreach (var s in Pieces)
                try { if (s.Mesh) UObject.Destroy(s.Mesh); } catch { }
        }
    }

    readonly Transform hull;
    readonly MeshFilter filter;
    readonly MeshRenderer stock;
    readonly Mesh source;
    readonly GameObject[] children;
    readonly MeshFilter[] filters;
    readonly MeshRenderer[] draws;
    readonly IntPtr[] materialIds;
    readonly MaterialList materials = new(), selected = new();
    Prepared prepared;
    MaterialPropertyBlock block;
    bool suppressed, disposed, hadOverrides, visible;
    int layer = -1;
    uint mask;

    Parts(Transform hull, ModelSpec spec)
    {
        this.hull = hull;
        filter = hull.GetComponent<MeshFilter>();
        stock = hull.GetComponent<MeshRenderer>();
        if (!filter || !stock || stock.forceRenderingOff)
            throw new InvalidOperationException("Missing or already suppressed Titan renderer");
        source = filter.sharedMesh;
        materialIds = new IntPtr[spec.Counts.Length];
        int count = spec.Sections.Length+1;
        children = new GameObject[count];
        filters = new MeshFilter[count];
        draws = new MeshRenderer[count];
    }

    internal static Parts Create(Transform hull, ModelSpec spec)
    {
        if (!hull || hull.name != spec.Marker) throw new ArgumentException("Unexpected Titan hull");
        var p = new Parts(hull, spec);
        try
        {
            p.prepared = Prepared.Acquire(p.source, spec);
            for (int i = 0; i < p.children.Length; i++) p.Attach(i);
            if (!p.Sync()) throw new InvalidOperationException("Titan renderer changed during bind");
            p.suppressed = true;
            p.stock.forceRenderingOff = true;
            foreach (var go in p.children) go.SetActive(true);
            return p;
        }
        catch { p.Dispose(); throw; }
    }

    int Index(string name)
    {
        if (disposed) throw new ObjectDisposedException(nameof(Parts));
        for (int i = 0; i < children.Length; i++)
            if (prepared.Pieces[i].Name == name) return i;
        throw new ArgumentException("Unknown Titan pivot " + name);
    }

    internal Transform Pivot(string name) => children[Index(name)].transform;
    internal Vector3 Rim(string name, int globalVertexID) => prepared.Rim(Index(name), globalVertexID);

    void Attach(int i)
    {
        var s = prepared.Pieces[i];
        // This prefix excludes the child from the helper's hidden donor pass.
        var go = children[i] = new GameObject("UAPort Titan part " + s.Name);
        go.SetActive(false);
        go.transform.SetParent(hull, false);
        go.transform.localPosition = s.Origin;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;
        filters[i] = go.AddComponent(Il2CppType.Of<MeshFilter>()).Cast<MeshFilter>();
        filters[i].sharedMesh = s.Mesh;
        var r = draws[i] = go.AddComponent(Il2CppType.Of<MeshRenderer>()).Cast<MeshRenderer>();
        r.shadowCastingMode = stock.shadowCastingMode;
        r.receiveShadows = stock.receiveShadows;
        r.lightProbeUsage = stock.lightProbeUsage;
        r.reflectionProbeUsage = stock.reflectionProbeUsage;
        r.motionVectorGenerationMode = stock.motionVectorGenerationMode;
        r.allowOcclusionWhenDynamic = stock.allowOcclusionWhenDynamic;
        r.sortingLayerID = stock.sortingLayerID;
        r.sortingOrder = stock.sortingOrder;
    }

    internal bool Sync()
    {
        if (disposed || !hull || !stock || !filter || !source || filter.sharedMesh != source) return false;
        if (suppressed && !stock.forceRenderingOff) return false;
        int currentLayer = hull.gameObject.layer;
        uint currentMask = stock.renderingLayerMask;
        bool shown = stock.enabled;
        bool changed = currentLayer != layer || currentMask != mask || shown != visible;
        stock.GetSharedMaterials(materials);
        if (materials.Count != materialIds.Length) return false;
        bool painted = layer < 0;
        for (int k = 0; k < materialIds.Length; k++)
        {
            var mat = materials[k];
            if (!mat) return false;
            if (materialIds[k] != mat.Pointer) painted = true;
            materialIds[k] = mat.Pointer;
        }
        bool hasOverrides = stock.HasPropertyBlock();
        if (hasOverrides || hadOverrides) block ??= new MaterialPropertyBlock();
        for (int i = 0; i < children.Length; i++)
        {
            var r = draws[i];
            var s = prepared.Pieces[i];
            if (!r || !s.Mesh || !filters[i] || filters[i].sharedMesh != s.Mesh ||
                !children[i] || children[i].transform.parent != hull) return false;
            if (changed)
            {
                children[i].layer = currentLayer;
                r.renderingLayerMask = currentMask;
                r.enabled = shown;
            }
            if (painted)
            {
                selected.Clear();
                foreach (int k in s.Slots) selected.Add(materials[k]);
                r.SetSharedMaterials(selected);
            }
            if (hasOverrides || hadOverrides)
            {
                stock.GetPropertyBlock(block);
                r.SetPropertyBlock(block.isEmpty ? null : block);
                for (int k = 0; k < s.Slots.Length; k++)
                {
                    stock.GetPropertyBlock(block, s.Slots[k]);
                    r.SetPropertyBlock(block.isEmpty ? null : block, k);
                }
            }
        }
        hadOverrides = hasOverrides;
        layer = currentLayer;
        mask = currentMask;
        visible = shown;
        return true;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { if (suppressed && stock) stock.forceRenderingOff = false; } catch { }
        foreach (var go in children)
        {
            try { if (go) go.SetActive(false); } catch { }
            try { if (go) UObject.Destroy(go); } catch { }
        }
        prepared?.Release();
    }
}
