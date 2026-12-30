using System;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using N=System.Numerics;
using U=UnityEngine.Object;

namespace Princeps.Transit;

// One local observer, the host's camera and layer, two reusable batches.
// These nodes have no scripts, lights, colliders, listeners or hit logic.
public sealed class StrikeFX : IDisposable
{
    public const string Key=ImpactAtlas.Key;
    readonly StrikeDisplay scene=new();
    Texture2D texture;
    Batch glow,dust;
    bool disposed;
    public int Active=>scene.Active;
    public int Capped=>scene.Capped;
    public int Cards=>scene.Plumes+scene.Lights;

    public StrikeFX(Transform parent,int layer,uint renderingLayerMask,Func<string,Stream> load)
    {
        if(!parent || layer is <0 or >31)throw new ArgumentException("Strike parent");
        ArgumentNullException.ThrowIfNull(load);
        try
        {
            var shader=Shader.Find("HDRP/Lit");
            if(!shader || !shader.isSupported || QualitySettings.activeColorSpace!=ColorSpace.Linear ||
                !SystemInfo.SupportsTextureFormat(TextureFormat.RGBA32))
                throw new InvalidDataException("Strike shader");
            const int size=ImpactAtlas.Size;
            var bytes=new Il2CppStructArray<byte>(size*size*4);
            using var input=load(Key);
            var atlas=new ImpactAtlas(input,bytes.AsSpan());
            if(FlashCover.Prepare(atlas,bytes.AsSpan())==0)throw new InvalidDataException("Flash tiles");
            var cut=new LightCut(atlas,bytes.AsSpan());
            texture=new Texture2D(size,size,TextureFormat.RGBA32,false,false);
            texture.name="Transit ordnance";
            texture.hideFlags=HideFlags.HideAndDontSave;
            texture.wrapMode=TextureWrapMode.Clamp;
            texture.filterMode=FilterMode.Bilinear;
            texture.anisoLevel=0;
            texture.SetPixelData<byte>(bytes,0);
            texture.Apply(false,true);
            glow=new Batch(parent,layer,renderingLayerMask,true,atlas,shader,texture,cut);
            dust=new Batch(parent,layer,renderingLayerMask,false,atlas,shader,texture);
        }
        catch {Dispose();throw;}
    }

    public bool Fire(int actor,in Discharge shot,N.Vector3 end,ImpactKind kind,bool ork,
                     Signs permitted,N.Vector3 normal=default)
        =>!disposed && scene.Fire(actor,shot,end,kind,ork,permitted,normal);

    public void Tick(float dt,N.Vector3 eye,N.Quaternion camera,IWitness observer)
    {
        if(disposed)return;
        try
        {
            scene.Tick(dt,eye,camera,observer);
            var normal=-N.Vector3.Transform(N.Vector3.UnitZ,camera);
            glow.Upload(eye,normal,scene.Glow,scene.Lights);
            dust.Upload(eye,normal,scene.Dust,scene.Plumes);
        }
        catch{Clear();throw;}
    }

    public void Clear()
    {
        scene.Clear();
        glow?.Hide();dust?.Hide();
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        Clear();
        glow?.Dispose();dust?.Dispose();
        if(texture)U.Destroy(texture);
        glow=dust=null;texture=null;
    }

    sealed class Batch : IDisposable
    {
        readonly ImpactAtlas atlas;
        readonly LightCut trim;
        readonly int width;
        readonly GameObject node;
        readonly MeshRenderer display;
        readonly Material surface;
        readonly Mesh mesh;
        readonly Il2CppStructArray<Vector3> positions,normals;
        readonly Il2CppStructArray<Vector2> uv;
        int previous;
        static Vector3 V(N.Vector3 a)=>new(a.X,a.Y,a.Z);
        static void Optional(Material m,string key,float value)
        {
            if(m.HasProperty(key))m.SetFloat(key,value);
        }

        static void Paint(Material m,Texture2D map,bool glow)
        {
            m.hideFlags=HideFlags.HideAndDontSave;
            m.SetFloat("_SurfaceType",1);
            m.SetFloat("_BlendMode",glow?1:0);
            m.SetFloat("_AlphaCutoffEnable",0);
            m.SetFloat("_DoubleSidedEnable",1);
            m.SetFloat("_ZWrite",0);
            m.SetFloat("_Metallic",0);
            m.SetFloat("_Smoothness",0);
            Optional(m,"_ZTestTransparent",(float)CompareFunction.LessEqual);
            Optional(m,"_TransparentZWrite",0);
            Optional(m,"_TransparentDepthPrepassEnable",0);
            Optional(m,"_TransparentDepthPostpassEnable",0);
            Optional(m,"_TransparentWritingMotionVec",0);
            Optional(m,"_EnableBlendModePreserveSpecularLighting",0);
            Optional(m,"_EnableFogOnTransparent",glow?0:1);
            Optional(m,"_TransparentSortPriority",glow?2:1);
            // The common lit base map carries both colour and coverage.
            // Rely on the same albedo-linked emission as the cockpit. A
            // separate emissive-map shader variant is deliberately avoided.
            if(!m.HasProperty("_AlbedoAffectEmissive")||!m.HasProperty("_EmissiveExposureWeight"))
                throw new InvalidDataException("Unsupported light modulation");
            m.SetFloat("_AlbedoAffectEmissive",1);
            m.SetFloat("_EmissiveExposureWeight",0);
            m.SetVector("_BaseColor",glow?new Vector4(.25f,.25f,.25f,1):new Vector4(.64f,.635f,.625f,1));
            m.SetTexture("_BaseColorMap",map);
            m.SetVector("_EmissiveColor",glow?new Vector4(8.56f,8.24f,7.92f,1):new Vector4(.375f,.36378f,.3552f,1));
            m.renderQueue=glow?3002:3001;
            if(!HDMaterial.ValidateMaterial(m) || !m.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") ||
               !m.IsKeywordEnabled("_DOUBLESIDED_ON") || m.IsKeywordEnabled("_EMISSIVE_COLOR_MAP") ||
               m.GetFloat("_AlbedoAffectEmissive")<.999f||m.GetFloat("_EmissiveExposureWeight")>.001f||
               m.GetFloat("_BlendMode")!=(glow?1:0)||
               m.renderQueue<2900 || m.GetFloat("_ZWrite")>.5f)
                throw new InvalidDataException("Unsupported strike composition");
        }

        internal Batch(Transform parent,int layer,uint mask,bool glow,ImpactAtlas source,Shader shader,Texture2D texture,LightCut cut=null)
        {
            atlas=source;
            trim=cut;
            width=trim==null?4:LightCut.Points;
            int capacity=glow?StrikeDisplay.GlowLimit:StrikeDisplay.DustLimit;
            try
            {
                node=new GameObject(glow?"Discharge":"Impact");
                node.hideFlags=HideFlags.HideAndDontSave;
                node.layer=layer;
                node.transform.SetParent(parent,false);
                node.SetActive(false);
                surface=new Material(shader);
                Paint(surface,texture,glow);
                positions=new Il2CppStructArray<Vector3>(capacity*width);
                normals=new Il2CppStructArray<Vector3>(capacity*width);
                uv=new Il2CppStructArray<Vector2>(capacity*width);
                int[] indices=new int[capacity*(trim==null?6:LightCut.Indices)];
                for(int i=0;i<capacity;i++)
                {
                    if(trim!=null)
                    {
                        LightCut.Faces(indices.AsSpan(i*LightCut.Indices,LightCut.Indices),i*width);
                        continue;
                    }
                    int j=i*6,k=i*4;
                    indices[j]=k;indices[j+1]=k+1;indices[j+2]=k+2;
                    indices[j+3]=k;indices[j+4]=k+2;indices[j+5]=k+3;
                }
                mesh=new Mesh();
                mesh.name=node.name;
                mesh.hideFlags=HideFlags.HideAndDontSave;
                mesh.MarkDynamic();
                mesh.vertices=positions;mesh.uv=uv;mesh.normals=normals;
                mesh.triangles=(Il2CppStructArray<int>)indices;
                node.AddComponent<MeshFilter>().sharedMesh=mesh;
                display=node.AddComponent<MeshRenderer>();
                display.sharedMaterial=surface;
                display.renderingLayerMask=mask;
                display.shadowCastingMode=ShadowCastingMode.Off;
                display.receiveShadows=false;
                display.allowOcclusionWhenDynamic=false;
            }
            catch{Dispose();throw;}
        }

        internal void Upload(N.Vector3 eye,N.Vector3 normal,Fragment[] cards,int count)
        {
            if(count==0){Hide();return;}
            var v=positions.AsSpan();
            var n=normals.AsSpan();
            var t=uv.AsSpan();
            Vector3 facing=V(normal);
            int end=width*count;
            Span<N.Vector3> shape=stackalloc N.Vector3[LightCut.Points];
            Span<N.Vector2> coords=stackalloc N.Vector2[LightCut.Points];
            if(previous>end)v.Slice(end,previous-end).Clear();
            for(int i=0;i<count;++i)
            {
                ref readonly var card=ref cards[i];
                int j=width*i;
                if(trim!=null)
                {
                    trim.Write(in card,atlas.UV[card.Frame],shape,coords);
                    for(int k=0;k<width;k++)
                    {
                        v[j+k]=V(shape[k]-eye);
                        n[j+k]=facing;
                        t[j+k]=new Vector2(coords[k].X,coords[k].Y);
                    }
                    continue;
                }
                v[j]=V(card.A-eye);v[j+1]=V(card.B-eye);
                v[j+2]=V(card.C-eye);v[j+3]=V(card.D-eye);
                n[j]=n[j+1]=n[j+2]=n[j+3]=facing;
                var q=atlas.UV[card.Frame];
                t[j]=new Vector2(q.X,q.Y);t[j+1]=new Vector2(q.Z,q.Y);
                t[j+2]=new Vector2(q.Z,q.W);t[j+3]=new Vector2(q.X,q.W);
            }
            previous=end;
            node.transform.SetPositionAndRotation(V(eye),Quaternion.identity);
            mesh.vertices=positions;
            mesh.uv=uv;
            mesh.normals=normals;
            mesh.RecalculateBounds();
            if(!node.activeSelf)node.SetActive(true);
        }

        internal void Hide(){if(node && node.activeSelf)node.SetActive(false);}
        public void Dispose()
        {
            if(node){Hide();U.Destroy(node);}
            if(mesh)U.Destroy(mesh);
            if(surface)U.Destroy(surface);
        }
    }
}
