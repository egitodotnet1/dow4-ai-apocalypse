using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using U=UnityEngine.Object;
using N=System.Numerics;

namespace Princeps.Transit;

internal sealed class SceneRig : Shell.IBuilder, IDisposable
{
    readonly GameObject root;
    readonly Texture2D[] maps=new Texture2D[16];
    readonly Material[] materials=new Material[18];
    readonly Mesh[] geometry=new Mesh[34];
    readonly Transform[] pivot=new Transform[34];
    readonly Shader shader;
    readonly uint mask;
    readonly int layer;
    readonly bool baneblade;
    readonly int[] belts=new int[18];
    Material[] set;
    bool disposed;
    internal int Triangles {get; private set;}
    internal int Draws {get; private set;}
    internal bool Alive => !disposed && root;
    internal Transform Root => root.transform;
    internal bool Has(int node) => pivot[node];

    static Vector3 V(N.Vector3 p) => new(p.X,p.Y,p.Z);
    static Quaternion Q(N.Quaternion q) => new(q.X,q.Y,q.Z,q.W);

    internal SceneRig(Transform parent,int layer,uint mask,Func<string,Stream> load,string key,int index)
    {
        ArgumentNullException.ThrowIfNull(load);
        if (!parent || layer is <0 or >31) throw new ArgumentException("Vehicle visual parent");
        shader=Shader.Find("HDRP/Lit");
        if (!shader || !shader.isSupported || QualitySettings.activeColorSpace!=ColorSpace.Linear ||
            !SystemInfo.SupportsTextureFormat(TextureFormat.DXT1))
            throw new InvalidOperationException("The vehicle requires linear HDRP and native BC1");
        baneblade=index==0;
        this.layer=layer;
        this.mask=mask;
        try
        {
            root=Node(parent,"AIA "+key);
            root.SetActive(false);
            using var stream=load(key);
            Shell.Read(stream,index,this);
        }
        catch { Dispose();throw; }
    }

    GameObject Node(Transform parent,string name)
    {
        var node=new GameObject(name);
        node.hideFlags=HideFlags.DontSave;
        node.layer=layer;
        node.transform.SetParent(parent,false);
        return node;
    }

    void Shell.IBuilder.Texture(int id,int w,int h,bool linear,int levels,byte[] blocks)
    {
        var t=maps[id]=new Texture2D(w,h,TextureFormat.DXT1,true,linear);
        t.name="Transit pigment "+id;
        t.hideFlags=HideFlags.HideAndDontSave;
        t.wrapMode=TextureWrapMode.Repeat;
        t.filterMode=FilterMode.Trilinear;
        t.anisoLevel=6;
        t.mipMapBias=-.14f;
        if (t.mipmapCount!=levels) throw new InvalidDataException("Native mip count mismatch");
        var bytes=(Il2CppStructArray<byte>)blocks;
        int pos=0;
        for (int level=0;level<levels;level++)
        {
            t.SetPixelData<byte>(bytes,level,pos);
            pos+=Shell.LevelBytes(w,h);
            w=Math.Max(1,w/2);
            h=Math.Max(1,h/2);
        }
        t.Apply(false,true);
    }

    // Preserve donor textures and specular response. Under the high desert
    // sun the running gear loses both shade and panel variation. Give the
    // textured shadow response a small warm floor, below the sky contribution.
    static void PaintGuard(Material m,int pigment,bool belt)
    {
        bool linked=m.HasProperty("_AlbedoAffectEmissive");
        bool top=pigment==2;
        m.SetFloat("_Metallic",belt ? .08f : .174f);
        m.SetFloat("_Smoothness",belt ? .16f : .267f);
        m.SetVector("_BaseColor",belt ? new Vector4(1.34f,1.32f,1.29f,1) :
            top ? new Vector4(.819f,.805f,.787f,1) : new Vector4(.872f,.855f,.839f,1));
        float inherit=belt ? .926f : top ? .908f : .863f;
        Vector4 fill=belt ? new Vector4(.714f,.683f,.667f,1) :
            top ? new Vector4(.19f,.185f,.184f,1) : new Vector4(.408f,.389f,.381f,1);
        // With a bright sky the default exposure multiplier also pushes the
        // fill toward black. Match the host's exposure-independent treatment
        // on dark plates and belts only. Never touch the game's exposure.
        if(!top && linked && m.HasProperty("_EmissiveExposureWeight"))
        {
            m.SetFloat("_EmissiveExposureWeight",0);
            inherit=belt ? .955f : .90f;
            fill=belt ? new Vector4(.106f,.101f,.096f,1) : new Vector4(.048f,.046f,.045f,1);
        }
        if(linked) m.SetFloat("_AlbedoAffectEmissive",inherit);
        else fill=top ? new Vector4(.018f,.017f,.017f,1) : new Vector4(.056f,.053f,.052f,1);
        m.SetVector("_EmissiveColor",fill);
    }

    void Shell.IBuilder.Surface(int id,int pigment,int normal,int belt)
    {
        var m=materials[id]=new Material(shader);
        m.name="Transit enamel "+id;
        m.hideFlags=HideFlags.HideAndDontSave;
        m.SetFloat("_SurfaceType",0);
        m.SetFloat("_AlphaCutoffEnable",0);
        m.SetFloat("_DoubleSidedEnable",1);
        m.SetFloat("_Metallic",belt==0 ? .23f : .12f);
        m.SetFloat("_Smoothness",belt==0 ? .29f : .17f);
        m.SetVector("_BaseColor",new Vector4(.748f,.738f,.719f,1));
        m.SetVector("_EmissiveColor",new Vector4(.025f,.027f,.031f,1));
        if (m.HasProperty("_AlbedoAffectEmissive")) m.SetFloat("_AlbedoAffectEmissive",1);
        m.SetTexture("_BaseColorMap",maps[pigment]);
        if (normal>=0)
        {
            m.SetTexture("_NormalMap",maps[normal]);
            m.SetFloat("_NormalMapSpace",0);
            m.SetFloat("_NormalScale",.78f);
        }
        if (!HDMaterial.ValidateMaterial(m) || !m.IsKeywordEnabled("_DOUBLESIDED_ON"))
            throw new InvalidDataException("Unsupported transit material");
        if (baneblade) PaintGuard(m,pigment,belt!=0);
        belts[id]=belt;
    }

    void Shell.IBuilder.Begin(int id,N.Vector3[] pos,N.Vector3[] normals,N.Vector2[] uv,int sections)
    {
        var mesh=geometry[id]=new Mesh();
        mesh.name="AIA vehicle part "+id;
        mesh.hideFlags=HideFlags.HideAndDontSave;
        var buffer=new Il2CppStructArray<Vector3>(pos.Length);
        var dst=MemoryMarshal.Cast<Vector3,N.Vector3>(buffer.AsSpan());
        pos.AsSpan().CopyTo(dst);
        mesh.vertices=buffer;
        normals.AsSpan().CopyTo(dst);
        mesh.normals=buffer;
        var tex=new Il2CppStructArray<Vector2>(uv.Length);
        uv.AsSpan().CopyTo(MemoryMarshal.Cast<Vector2,N.Vector2>(tex.AsSpan()));
        mesh.uv=tex;
        mesh.subMeshCount=sections;
        set=new Material[sections];
    }

    void Shell.IBuilder.Batch(int joint,int index,int material,int[] faces)
    {
        set[index]=materials[material];
        geometry[joint].SetTriangles((Il2CppStructArray<int>)faces,index);
        Triangles+=faces.Length/3;
        Draws++;
    }

    void Shell.IBuilder.End(int id)
    {
        var node=Node(root.transform,"AIA joint "+id);
        pivot[id]=node.transform;
        var mesh=geometry[id];
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        node.AddComponent<MeshFilter>().sharedMesh=mesh;
        var r=node.AddComponent<MeshRenderer>();
        r.sharedMaterials=new Il2CppReferenceArray<Material>(set);
        r.renderingLayerMask=mask;
        r.shadowCastingMode=ShadowCastingMode.On;
        r.receiveShadows=true;
        r.allowOcclusionWhenDynamic=false;
        mesh.UploadMeshData(true);
        set=null;
    }

    internal void Seat(N.Vector3 feet,N.Quaternion rotation)
    {
        if (!Alive) return;
        root.transform.SetPositionAndRotation(V(feet),Q(rotation));
        if (!root.activeSelf) root.SetActive(true);
    }

    internal void Pose(int joint,N.Vector3 offset,N.Quaternion turn)
    {
        Transform part=pivot[joint];
        if (!part) return;
        part.localPosition=V(offset);
        part.localRotation=Q(turn);
    }

    internal void Scale(int joint,N.Vector3 factors)
    {
        if (pivot[joint]) pivot[joint].localScale=V(factors);
    }

    internal void Belt(float left,float right)
    {
        for (int i=0;i<belts.Length;i++)
        {
            int id=belts[i];
            if (id==0) continue;
            float metres=id<0 ? left : right;
            bool ork=Math.Abs(id)==2;
            float phase=MathF.IEEERemainder(metres*(ork ? -.03363f : .08186f),1);
            var offset=ork ? new Vector2(phase,0) : new Vector2(0,phase);
            var m=materials[i];
            m.SetTextureOffset("_BaseColorMap",offset);
            if (ork) m.SetTextureOffset("_NormalMap",offset);
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed=true;
        if (root) { root.SetActive(false);U.Destroy(root); }
        foreach (var g in geometry) if (g) U.Destroy(g);
        foreach (var m in materials) if (m) U.Destroy(m);
        foreach (var t in maps) if (t) U.Destroy(t);
    }
}
