using System;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using N=System.Numerics;
using U=UnityEngine.Object;

namespace Princeps.Transit;

// Optional Sunreach contact pass. The parent is an identity-scale visual root.
// No Unity update hook. The observer supplies the complete visible set each tick.
public sealed class GroundInk : IDisposable
{
    GroundForms patches;
    GameObject node;
    Material material;
    Texture2D ramp;
    Mesh mesh;
    Il2CppStructArray<Vector3> positions;
    Il2CppStructArray<Vector2> shades;
    Il2CppStructArray<int> index;
    Vector3 anchor;
    bool requested=true,live,disposed;
    int lastVertices,lastIndices;
    public bool Available {get;private set;}
    public string Fault {get;private set;}
    public int Count=>patches?.Count??0;
    public int Triangles=>(patches?.Indices??0)/3;
    public int Capped=>patches?.Capped??0;
    public int Rejected=>patches?.Rejected??0;
    public int Probes=>patches?.Probes??0;
    public int Uploads {get;private set;}
    public bool Enabled
    {
        get=>Available && requested;
        set
        {
            requested=value;
            if(!requested)Clear();
        }
    }

    static void Set(Material m,string name,float v)
    {
        if(m.HasProperty(name))m.SetFloat(name,v);
    }

    void Setup(Transform parent,int layer,uint renderingLayerMask)
    {
        if(!parent || layer is <0 or >31)throw new ArgumentException("Ground parent");
        var shader=Shader.Find("HDRP/Lit");
        if(!shader || !shader.isSupported || QualitySettings.activeColorSpace!=ColorSpace.Linear ||
           !SystemInfo.SupportsTextureFormat(TextureFormat.RGBA32))throw new InvalidOperationException("Contact shader");
        // One linear lookup converts interpolated occlusion to coverage.
        var bytes=new Il2CppStructArray<byte>(256*4);
        var mask=bytes.AsSpan();
        for(int i=0;i<256;i++)mask[4*i+3]=(byte)i;
        ramp=new Texture2D(256,1,TextureFormat.RGBA32,false,true);
        ramp.name="Contact coverage";
        ramp.hideFlags=HideFlags.HideAndDontSave;
        ramp.wrapMode=TextureWrapMode.Clamp;
        ramp.filterMode=FilterMode.Bilinear;
        ramp.anisoLevel=0;
        ramp.SetPixelData<byte>(bytes,0);
        ramp.Apply(false,true);
        material=new Material(shader);
        var m=material;
        m.name="Ground contact";
        m.hideFlags=HideFlags.HideAndDontSave;
        m.SetFloat("_SurfaceType",1);
        m.SetFloat("_BlendMode",0);
        m.SetFloat("_AlphaCutoffEnable",0);
        m.SetFloat("_DoubleSidedEnable",0);
        m.SetFloat("_ZWrite",0);
        m.SetFloat("_Metallic",1);
        m.SetFloat("_Smoothness",0);
        Set(m,"_ZTestTransparent",(float)CompareFunction.LessEqual);
        Set(m,"_TransparentZWrite",0);
        Set(m,"_TransparentDepthPrepassEnable",0);
        Set(m,"_TransparentDepthPostpassEnable",0);
        Set(m,"_TransparentWritingMotionVec",0);
        Set(m,"_EnableBlendModePreserveSpecularLighting",0);
        Set(m,"_EnableFogOnTransparent",1);
        Set(m,"_TransparentSortPriority",0);
        m.SetVector("_BaseColor",new Vector4(1,1,1,1));
        m.SetTexture("_BaseColorMap",ramp);
        m.renderQueue=3000;
        if(!HDMaterial.ValidateMaterial(m) || !m.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") ||
           m.renderQueue<2900 || m.GetFloat("_ZWrite")>.5f || m.GetFloat("_BlendMode")>.5f)
            throw new InvalidOperationException("Contact transparency");
        node=new GameObject("Local ground contact");
        node.hideFlags=HideFlags.HideAndDontSave;
        node.layer=layer;
        node.transform.SetParent(parent,false);
        node.SetActive(false);
        positions=new Il2CppStructArray<Vector3>(GroundForms.Limit);
        shades=new Il2CppStructArray<Vector2>(GroundForms.Limit);
        index=new Il2CppStructArray<int>(GroundForms.IndexLimit);
        var normals=new Il2CppStructArray<Vector3>(GroundForms.Limit);
        normals.AsSpan().Fill(Vector3.up);
        mesh=new Mesh();
        mesh.name=node.name;
        mesh.hideFlags=HideFlags.HideAndDontSave;
        mesh.MarkDynamic();
        mesh.vertices=positions;mesh.uv=shades;mesh.normals=normals;mesh.triangles=index;
        node.AddComponent<MeshFilter>().sharedMesh=mesh;
        var display=node.AddComponent<MeshRenderer>();
        display.sharedMaterial=m;
        display.shadowCastingMode=ShadowCastingMode.Off;
        display.receiveShadows=false;
        display.renderingLayerMask=renderingLayerMask;
        display.allowOcclusionWhenDynamic=false;
    }

    public GroundInk(Transform parent,int layer,uint renderingLayerMask,Func<float,float,float> surface)
    {
        try
        {
            patches=new GroundForms(surface);
            Setup(parent,layer,renderingLayerMask);
            Available=true;
        }
        catch(Exception e){Fail(e);}
    }

    public void Begin(N.Vector3 eye)
    {
        live=Enabled;
        if(live)patches.Begin(eye);
    }

    public bool Add(ContactKind kind,N.Vector3 feet,N.Quaternion rotation,bool visible,bool groundedOnSand,float ramp01=0)
    {
        if(!live)return false;
        try{return patches.Add(kind,feet,rotation,visible,groundedOnSand,ramp01);}
        catch(Exception e){Fail(e);return false;}
    }

    public void End()
    {
        if(!live)return;
        live=false;
        try
        {
            if(patches.Indices==0){Hide();return;}
            var p=positions.AsSpan();
            var q=shades.AsSpan();
            var f=index.AsSpan();
            var start=patches.Vertices[0];
            var next=new Vector3(start.X,start.Y,start.Z);
            bool reset=lastVertices==0 || (next-anchor).sqrMagnitude>256;
            if(reset)
            {
                anchor=next;
                node.transform.SetPositionAndRotation(anchor,Quaternion.identity);
            }
            int end=patches.Used;
            int before=lastVertices;
            bool moved=reset || before!=end;
            bool contrast=before!=end;
            for(int j=0;j<end;j++)
            {
                ref readonly var v=ref patches.Vertices[j];
                var at=new Vector3(v.X-anchor.x,v.Y-anchor.y,v.Z-anchor.z);
                var u=new Vector2((.5f+255*v.W)/256,.5f);
                if(!moved && (p[j].x!=at.x || p[j].y!=at.y || p[j].z!=at.z))moved=true;
                if(!contrast && q[j].x!=u.x)contrast=true;
                p[j]=at;q[j]=u;
            }
            if(before>end)p.Slice(end,before-end).Clear();
            int n=patches.Indices;
            var source=patches.Faces.AsSpan(0,n);
            bool rebuilt=lastIndices!=n || !source.SequenceEqual(f[..n]);
            if(rebuilt)
            {
                source.CopyTo(f);
                if(lastIndices>n)f.Slice(n,lastIndices-n).Clear();
            }
            if(moved)mesh.vertices=positions;
            if(contrast)mesh.uv=shades;
            if(rebuilt)mesh.triangles=index;
            if(moved || rebuilt)mesh.RecalculateBounds();
            if(moved || rebuilt || contrast)++Uploads;
            lastVertices=end;lastIndices=n;
            if(!node.activeSelf)node.SetActive(true);
        }
        catch(Exception e){Fail(e);}
    }

    void Hide(){if(node && node.activeSelf)node.SetActive(false);}
    public void Clear()
    {
        live=false;
        patches?.Clear();
        Hide();
    }

    void Fail(Exception e)
    {
        Fault=e.GetType().Name+" "+e.Message;
        Dispose();
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        Available=false;
        Clear();
        if(node)U.Destroy(node);
        if(mesh)U.Destroy(mesh);
        if(material)U.Destroy(material);
        if(ramp)U.Destroy(ramp);
        node=null;mesh=null;material=null;ramp=null;
        positions=null;shades=null;index=null;patches=null;
    }
}
