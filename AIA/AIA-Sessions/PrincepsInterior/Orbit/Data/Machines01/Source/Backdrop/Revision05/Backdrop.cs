using System;
using System.IO;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using N = System.Numerics;
using U = UnityEngine.Object;

namespace Princeps.Transit;

// The valley keeps its native opaque ground. The two distant strata can be
// drawn together as an early full-opacity forward surface with depth tests.
public sealed class Backdrop : IDisposable
{
    readonly Landscape field;
    readonly GameObject root;
    readonly Mesh mesh;
    readonly MeshRenderer renderer;
    readonly Material surface;
    Material ranges;
    bool late;
    public string Finish {get; private set;} = "opaque";
    public bool Distant => late;
    readonly Il2CppStructArray<Vector3> upload;
    N.Vector3 last;
    float lastFar;
    bool placed,disposed;

    public int Updates {get; private set;}
    public int VertexCount => field.Position.Length;
    public int Triangles {get; private set;}
    public float VisualFloor(float x,float z) => field.VisualFloor(x,z);

    public Backdrop(Camera camera,int layer) : this(camera,layer,Open) { }

    static Stream Open(string key) => typeof(Backdrop).Assembly.GetManifestResourceStream(key)
        ?? throw new FileNotFoundException("Missing embedded backdrop",key);

    public Backdrop(Camera camera,int layer,Func<string,Stream> load)
    {
        if (!camera || layer is <0 or >31) throw new ArgumentException("Sunreach camera / layer");
        var ground = GameObject.Find("AIA_UA_ground");
        var source = ground ? ground.GetComponent<MeshRenderer>() : null;
        if (!source || !source.sharedMaterial || !source.sharedMaterial.HasProperty("_BaseColorMap"))
            throw new InvalidOperationException("Build after Sunreach terrain is ready");
        var paint = source.sharedMaterial.GetTexture("_BaseColorMap");
        if (!paint || paint.width!=8192 || paint.height!=8192)
            throw new InvalidDataException("Expected the Sunreach sand atlas");
        using (var stream = load(Landscape.Key)) field = new Landscape(stream);
        try
        {
            root = new GameObject("AIA_UA_SunreachRanges");
            root.SetActive(false);
            root.hideFlags = HideFlags.DontSave;
            root.layer = layer;
            mesh = new Mesh { name="Sunreach outlands", hideFlags=HideFlags.HideAndDontSave };
            mesh.MarkDynamic();
            int n = field.Position.Length;
            var normals = new Vector3[n];
            var uv = new Vector2[n];
            for (int i=0;i<n;i++)
            {
                var v=field.Normal[i];
                normals[i] = new Vector3(v.X,v.Y,v.Z);
                var st = Dune.Uv(field.Position[i]);
                uv[i] = new Vector2(st.X,st.Y);
            }
            upload = new Il2CppStructArray<Vector3>(n);
            Upload(camera);
            mesh.normals = normals;
            mesh.uv = uv;
            var a=field.Strata[0];
            var b=field.Strata[1];
            var c=field.Strata[2];
            var beyond=new int[b.Length+c.Length];
            b.CopyTo(beyond,0);
            c.CopyTo(beyond,b.Length);
            mesh.subMeshCount=2;
            mesh.SetTriangles((Il2CppStructArray<int>)a,0);
            mesh.SetTriangles((Il2CppStructArray<int>)beyond,1);
            Triangles=(a.Length+beyond.Length)/3;
            // Clone the colour, diffuse lighting response and texture reference.
            // Do not carry the normal detail pass onto the distant ridgelines.
            surface = new Material(source.sharedMaterial);
            surface.name = "Sunreach distance sand";
            surface.hideFlags = HideFlags.HideAndDontSave;
            surface.DisableKeyword("_DETAIL_MAP");
            surface.DisableKeyword("_NORMALMAP");
            surface.SetTextureScale("_BaseColorMap",Vector2.one);
            surface.SetTextureOffset("_BaseColorMap",Vector2.zero);
            mesh.bounds = new Bounds(Vector3.zero,new Vector3(6600,4600,6600));
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = root.AddComponent<MeshRenderer>();
            LateSand(true);
            renderer.renderingLayerMask = source.renderingLayerMask;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.allowOcclusionWhenDynamic = false;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
            root.SetActive(true);
        }
        catch { Dispose();throw; }
    }

    // Optional visual comparison. Never edit the map material, a volume,
    // camera, faction, unit, light or field visibility. Keep depth tests so
    // the native scene and the foreground of the mountain range occlude it.
    public bool LateSand(bool enable)
    {
        if (disposed || !renderer) return false;
        if (enable && !ranges && Finish=="opaque")
        {
            try { BuildRange(); }
            catch (Exception fault) { Finish="opaque fallback "+fault.GetType().Name; }
        }
        late=enable && ranges && Finish=="ready";
        var materials=new Material[] {surface,late ? ranges : surface};
        renderer.sharedMaterials=new Il2CppReferenceArray<Material>(materials);
        return late;
    }

    void BuildRange()
    {
        ranges=new Material(surface);
        var m=ranges;
        m.hideFlags=HideFlags.HideAndDontSave;
        m.name="Sunreach distant ridges";
        foreach (string key in new [] {"_SurfaceType","_BlendMode","_ZWrite","_TransparentZWrite","_BaseColor"})
            if (!m.HasProperty(key)) { Finish="missing "+key;return; }
        // Check90 and Check93 share a surveyed 361,304-point range sample.
        // Apply the median linear-light ratio per channel to this clone only.
        m.SetColor("_BaseColor",new Color(.242f,.269f,.367f,1));
        if (m.HasProperty("_EmissiveColor"))
            m.SetColor("_EmissiveColor",new Color(.026f,.026f,.029f,1));
        m.SetFloat("_SurfaceType",1);
        m.SetFloat("_BlendMode",0);
        m.SetFloat("_ZWrite",1);
        m.SetFloat("_TransparentZWrite",1);
        if (m.HasProperty("_ZTestTransparent")) m.SetFloat("_ZTestTransparent",(float)CompareFunction.LessEqual);
        if (m.HasProperty("_TransparentDepthPrepassEnable")) m.SetFloat("_TransparentDepthPrepassEnable",0);
        if (m.HasProperty("_TransparentDepthPostpassEnable")) m.SetFloat("_TransparentDepthPostpassEnable",0);
        if (m.HasProperty("_EnableFogOnTransparent")) m.SetFloat("_EnableFogOnTransparent",1);
        if (m.HasProperty("_TransparentSortPriority")) m.SetFloat("_TransparentSortPriority",-80);
        if (m.HasProperty("_EnableBlendModePreserveSpecularLighting")) m.SetFloat("_EnableBlendModePreserveSpecularLighting",0);
        m.renderQueue=2920;
        if (!HDMaterial.ValidateMaterial(m) || m.renderQueue<2900 || m.renderQueue>3000 ||
            !m.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") || m.GetFloat("_ZWrite")<.5f ||
            m.GetFloat("_TransparentZWrite")<.5f) { Finish="rejected";return; }
        Finish="ready";
    }

    void Upload(Camera camera)
    {
        var e = camera.transform.position;
        var eye = new N.Vector3(e.x,e.y,e.z);
        float far = camera.farClipPlane;
        if (!(far>650 && float.IsFinite(far+eye.LengthSquared())))
            throw new InvalidOperationException("Invalid Sunreach camera");
        if (placed && MathF.Abs(far-lastFar)<.01f && N.Vector3.DistanceSquared(eye,last)<.0324f) return;
        var dst = MemoryMarshal.Cast<Vector3,N.Vector3>(upload.AsSpan());
        field.Project(eye,far,dst);
        mesh.vertices = upload;
        last = eye;
        lastFar = far;
        placed = true;
        Updates++;
    }

    public void Tick(Camera camera,float delta)
    {
        if (!disposed && camera && root && delta>=0) Upload(camera);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (renderer) renderer.enabled=false;
        if (root) {root.SetActive(false);U.Destroy(root);}
        if (mesh) U.Destroy(mesh);
        if (ranges) U.Destroy(ranges);
        if (surface) U.Destroy(surface);
    }
}
