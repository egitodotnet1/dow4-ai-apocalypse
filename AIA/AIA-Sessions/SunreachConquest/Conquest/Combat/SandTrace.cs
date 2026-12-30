using System;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Princeps.Sunreach;
using Princeps.Transit;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using U=UnityEngine.Object;

namespace Princeps.Ground;

// One grounded surface for all the pitted ground. It shares the terrain's
// indices, diagonal and normals. There is no second collider or depth write.
internal sealed class SandTrace:IDisposable
{
    readonly Sinter stain=new();
    readonly GameObject body;
    readonly Material pigment;
    readonly Texture2D sheet,relief;
    readonly MeshFilter filter;
    Mesh mesh;
    Il2CppStructArray<Vector3> points,normals;
    Il2CppStructArray<Vector2> uv;
    int capacity,previous;

    internal SandTrace(Transform ground)
    {
        try
        {
            var shader=Shader.Find("HDRP/Lit");
            if(!shader||!shader.isSupported)throw new InvalidDataException("No ground pigment material");
            using(var stream=District.Checked(Charter.Crust,Charter.CrustHash))
            {
                sheet=Read(stream,false,"Sunreach exposed soil");
                relief=Read(stream,true,"Sunreach fused grains");
                if(stream.ReadByte()!=-1)throw new InvalidDataException("Trailing ground pigment");
            }
            pigment=new Material(shader);
            pigment.hideFlags=HideFlags.HideAndDontSave;
            pigment.SetTexture("_BaseColorMap",sheet);
            pigment.SetVector("_BaseColor",new Vector4(.956f,.948f,.934f,1));
            pigment.SetTexture("_NormalMap",relief);
            pigment.SetFloat("_NormalScale",.94f);
            if(pigment.HasProperty("_NormalMapSpace"))pigment.SetFloat("_NormalMapSpace",0);
            pigment.SetFloat("_SurfaceType",1);
            pigment.SetFloat("_BlendMode",0);
            pigment.SetFloat("_AlphaCutoffEnable",0);
            pigment.SetFloat("_DoubleSidedEnable",0);
            pigment.SetFloat("_Metallic",.071f);
            pigment.SetFloat("_Smoothness",.243f);
            pigment.SetFloat("_ZWrite",0);
            void Opt(string name,float f){if(pigment.HasProperty(name))pigment.SetFloat(name,f);}
            Opt("_ZTestTransparent",(float)CompareFunction.LessEqual);
            Opt("_EnableFogOnTransparent",1);
            Opt("_EnableBlendModePreserveSpecularLighting",0);
            Opt("_TransparentZWrite",0);
            Opt("_TransparentDepthPrepassEnable",0);
            Opt("_TransparentDepthPostpassEnable",0);
            Opt("_TransparentWritingMotionVec",0);
            Opt("_TransparentSortPriority",-3);
            pigment.renderQueue=2997;
            if(!HDMaterial.ValidateMaterial(pigment)||!pigment.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT")||
               pigment.GetFloat("_ZWrite")>.5f||pigment.renderQueue<2900)throw new InvalidDataException("Loss of soil coverage");
            body=new GameObject("Sunreach displaced soil");
            body.hideFlags=HideFlags.HideAndDontSave;
            body.layer=ground.gameObject.layer;
            body.SetActive(false);
            body.transform.SetParent(ground,false);
            filter=body.AddComponent<MeshFilter>();
            var renderer=body.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=pigment;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.renderingLayerMask=1;
            renderer.allowOcclusionWhenDynamic=false;
        }
        catch{Dispose();throw;}
    }

    static Texture2D Read(Stream source,bool linear,string name)
    {
        var memory=new Il2CppStructArray<byte>(Sinter.Chain);
        var left=memory.AsSpan();
        while(!left.IsEmpty)
        {
            int n=source.Read(left);
            if(n<=0)throw new InvalidDataException("Incomplete ground map");
            left=left[n..];
        }
        var t=new Texture2D(Sinter.Size,Sinter.Size,TextureFormat.BC7,true,linear);
        try
        {
            if(t.format!=TextureFormat.BC7||t.mipmapCount!=12)throw new InvalidDataException("BC7 ground maps");
            t.name=name;
            t.hideFlags=HideFlags.HideAndDontSave;
            t.LoadRawTextureData(memory);
            t.Apply(false,true);
            t.wrapMode=TextureWrapMode.Clamp;
            t.filterMode=FilterMode.Trilinear;
            t.anisoLevel=8;
            return t;
        }
        catch{U.Destroy(t);throw;}
    }

    void Reserve()
    {
        if(stain.Count<=capacity)return;
        int n=Math.Max(512,capacity);
        while(n<stain.Count)n*=2;
        var indices=new Il2CppStructArray<int>(6*n);
        var ids=indices.AsSpan();
        for(int i=0;i<n;i++)
        {
            int k=i*6,p=i*4;
            ids[k]=p;ids[k+1]=p+1;ids[k+2]=p+2;
            ids[k+3]=p+2;ids[k+4]=p+1;ids[k+5]=p+3;
        }
        points=new(n*4);normals=new(n*4);uv=new(n*4);
        if(mesh)U.Destroy(mesh);
        mesh=new Mesh();
        mesh.hideFlags=HideFlags.HideAndDontSave;
        mesh.name=body.name;
        if(n*4>=65000)mesh.indexFormat=IndexFormat.UInt32;
        mesh.MarkDynamic();
        mesh.vertices=points;
        mesh.triangles=indices;
        filter.sharedMesh=mesh;
        capacity=n;
        previous=0;
    }

    internal void Draw(Sand landscape,ReadOnlySpan<Vector3> set,ReadOnlySpan<Vector3> normal)
    {
        stain.Touch(landscape);
        if(stain.Count<=0)return;
        Reserve();
        var pts=points.AsSpan();
        var ns=normals.AsSpan();
        var coord=uv.AsSpan();
        int end=0;
        for(int i=0;i<stain.Count;i++)
        for(int corner=0;corner<4;corner++)
        {
            int k=stain.Index(i,corner);
            var p=set[k];
            var uv0=stain.Chart(i,p.x,p.z);
            p.y+=Sinter.HeightBias;
            pts[end]=p;ns[end]=normal[k];
            coord[end++]=new Vector2(uv0.X,uv0.Y);
        }
        if(previous>end)pts.Slice(end,previous-end).Clear();
        previous=end;
        mesh.vertices=points;
        mesh.normals=normals;
        mesh.uv=uv;
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        if(!body.activeSelf)body.SetActive(true);
    }

    public void Dispose()
    {
        if(body){body.SetActive(false);U.Destroy(body);}
        if(mesh)U.Destroy(mesh);
        if(pigment)U.Destroy(pigment);
        if(sheet)U.Destroy(sheet);
        if(relief)U.Destroy(relief);
    }
}
