using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using U=UnityEngine.Object;
using N=System.Numerics;

namespace Princeps.Transit;

// One static parent on the same layer as the observer. All resources are
// local. Neither an existing material nor the camera or pipeline is edited.
internal sealed class Penetration:IDisposable
{
    readonly Eruption geometry;
    readonly Layer[] layers=new Layer[6];
    readonly Texture2D[] maps=new Texture2D[4];
    bool disposed;
    GameObject vent;
    HDAdditionalLightData light;
    internal bool HasBedLight=>!disposed&&light;
    internal float Lumens {get;private set;}
    internal bool HasDistortion=>!disposed&&layers[1]!=null;
    internal int Clipped=>geometry.Clipped;
    internal int Faces=>geometry.Faces;
    internal int Draws {get;private set;}

    internal Penetration(Transform parent,int layer,uint mask,Convection bank,
                          Func<float,float,float> terrain,Func<float,float,float> before,
                          Func<float,float,float> resting)
    {
        if(!parent||layer<0||layer>31||bank==null)throw new ArgumentException("Impact setup");
        geometry=new Eruption(terrain,before,resting);
        try
        {
            var lit=Shader.Find("HDRP/Lit");
            var unlit=Shader.Find("HDRP/Unlit");
            if(!lit||!lit.isSupported||QualitySettings.activeColorSpace!=ColorSpace.Linear||
               SystemInfo.maxTextureSize<4096)throw new InvalidDataException("No linear HDRP field");
            Load(0,bank.Soil,256,256,false,6);
            Load(1,bank.Vector,256,256,true,1);
            Load(2,bank.Spectrum,32,256,false,1);
            Load(3,bank.Column,2048,4096,false,3);
            PrepareLight(parent,layer,mask);
            for(int i=0;i<6;i++)
            {
                if(i==1&&(!unlit||!unlit.isSupported))continue;
                int channel=i switch {0=>0,1=>1,2 or 5=>2,_=>3};
                try
                {
                    layers[i]=new Layer(parent,layer,mask,geometry.Parts[i],i==1?unlit:lit,maps[channel]);
                }
                catch(Exception)when(i==1)
                {
                    // The player may have stripped the distortion pass.
                    // Retain the graded condensation surfaces and actual fire.
                    layers[i]=null;
                }
            }
        }
        catch{Dispose();throw;}
    }

    void PrepareLight(Transform parent,int layer,uint mask)
    {
        try
        {
            vent=new GameObject("Sunreach buried contact");
            vent.SetActive(false);
            vent.hideFlags=HideFlags.HideAndDontSave;
            vent.layer=layer;
            vent.transform.SetParent(parent,false);
            var point=vent.AddComponent<Light>();
            point.type=LightType.Point;
            point.shadows=LightShadows.None;
            point.renderingLayerMask=unchecked((int)mask);
            light=vent.GetComponent<HDAdditionalLightData>();
            if(!light)light=vent.AddComponent<HDAdditionalLightData>();
            light.type=HDLightType.Point;
            light.shadowDimmer=0;
            light.color=new Color(1,.557f,.232f);
            light.SetRange(38);
            light.SetIntensity(0,LightUnit.Lumen);
        }
        catch
        {
            if(vent)U.Destroy(vent);
            vent=null;
            light=null;
        }
    }

    void Illuminate(RailWitness w)
    {
        Lumens=0;
        if(!light||!vent)return;
        N.Vector3 p=default;
        if(w!=null&&w.Through)Lumens=Eruption.BedLight(w.Site,w.ImpactAge,out p);
        if(Lumens<=340)
        {
            Lumens=0;
            if(vent.activeSelf)vent.SetActive(false);
            return;
        }
        vent.transform.position=new Vector3(p.X,p.Y,p.Z);
        light.SetIntensity(Lumens,LightUnit.Lumen);
        if(!vent.activeSelf)vent.SetActive(true);
    }

    void Load(int index,byte[] pixels,int width,int height,bool linear,int levels)
    {
        var map=maps[index]=new Texture2D(width,height,TextureFormat.RGBA32,levels,linear);
        map.hideFlags=HideFlags.HideAndDontSave;
        map.name="Ground flow "+index;
        map.wrapMode=TextureWrapMode.Clamp;
        map.filterMode=levels==1?FilterMode.Bilinear:FilterMode.Trilinear;
        map.anisoLevel=levels==1?1:4;
        map.SetPixelData<byte>((Il2CppStructArray<byte>)pixels,0,0);
        map.Apply(levels>1,true);
    }

    internal void Draw(RailWitness witness,N.Quaternion gaze)
    {
        if(disposed)return;
        try
        {
            geometry.Draw(witness,gaze);
            Illuminate(Steering.Unit(gaze)?witness:null);
            Draws=0;
            for(int i=0;i<layers.Length;i++)
            {
                if(layers[i]!=null&&layers[i].Update(geometry.Eye))Draws++;
            }
        }
        catch
        {
            // Never strand a moving pressure surface on a stale frame.
            Clear();
            throw;
        }
    }
    internal void Clear()
    {
        geometry.Clear();
        Illuminate(null);
        Draws=0;
        foreach(var layer in layers)layer?.Hide();
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        if(vent){vent.SetActive(false);U.Destroy(vent);}
        Lumens=0;
        foreach(var layer in layers)layer?.Dispose();
        foreach(var sheet in maps)if(sheet)U.Destroy(sheet);
    }

    sealed class Layer:IDisposable
    {
        readonly EruptionMesh part;
        readonly GameObject node;
        readonly Mesh mesh;
        readonly Material surface;
        readonly Il2CppStructArray<Vector3> points,normals;
        readonly Il2CppStructArray<Vector2> uv;
        readonly Il2CppStructArray<int> indices;
        bool active;
        static Vector3 V(N.Vector3 p)=>new(p.X,p.Y,p.Z);

        static void Value(Material m,string prop,float number)
        {
            if(m.HasProperty(prop))m.SetFloat(prop,number);
        }
        static void Style(Material m,EruptionPass pass,Texture2D map)
        {
            bool warp=pass==EruptionPass.Refraction,solid=pass==EruptionPass.Granite;
            bool flame=pass==EruptionPass.Fire||pass==EruptionPass.Hot;
            int order=(int)pass;
            m.hideFlags=HideFlags.HideAndDontSave;
            m.name="Sunreach "+pass;
            m.SetFloat("_SurfaceType",solid?0:1);
            m.SetFloat("_DoubleSidedEnable",1);
            m.SetFloat("_AlphaCutoffEnable",0);
            Value(m,"_BlendMode",0);
            Value(m,"_ZWrite",solid?1:0);
            Value(m,"_TransparentZWrite",0);
            Value(m,"_ZTestTransparent",(float)CompareFunction.LessEqual);
            Value(m,"_TransparentDepthPrepassEnable",0);
            Value(m,"_TransparentDepthPostpassEnable",0);
            Value(m,"_TransparentWritingMotionVec",0);
            Value(m,"_EnableBlendModePreserveSpecularLighting",0);
            Value(m,"_EnableFogOnTransparent",flame?0:1);
            Value(m,"_TransparentSortPriority",order);
            m.renderQueue=solid?2000:3000+order;
            if(warp)
            {
                if(!m.HasProperty("_DistortionEnable")||!m.HasProperty("_DistortionOnly")||
                    !m.HasProperty("_DistortionVectorMap"))throw new InvalidDataException("Refraction unavailable");
                m.SetFloat("_DistortionEnable",1);
                m.SetFloat("_DistortionOnly",1);
                m.SetFloat("_DistortionDepthTest",1);
                m.SetFloat("_DistortionBlendMode",0);
                m.SetFloat("_DistortionVectorScale",2);
                m.SetFloat("_DistortionVectorBias",-1);
                m.SetFloat("_DistortionScale",Eruption.Scale);
                m.SetFloat("_DistortionBlurScale",.16f);
                m.SetFloat("_DistortionBlurRemapMin",0);
                m.SetFloat("_DistortionBlurRemapMax",1);
                m.SetTexture("_DistortionVectorMap",map);
                m.SetVector("_UnlitColor",new Vector4(0,0,0,0));
                if(!HDMaterial.ValidateMaterial(m)||m.FindPass("DistortionVectors")<0||
                   !m.GetShaderPassEnabled("DistortionVectors")||m.GetShaderPassEnabled("ForwardOnly"))
                    throw new InvalidDataException("Unsupported HDRP distortion");
                return;
            }
            if(!m.HasProperty("_AlbedoAffectEmissive")||!m.HasProperty("_EmissiveExposureWeight"))
                throw new InvalidDataException("No exposure control");
            m.SetFloat("_Smoothness",solid ? .135f:0);
            m.SetFloat("_Metallic",solid ? .026f:0);
            m.SetTexture("_BaseColorMap",map);
            float alpha=pass==EruptionPass.Mist ? .342f:pass==EruptionPass.Fire ? .938f:1;
            m.SetVector("_BaseColor",new Vector4(1,1,1,alpha));
            m.SetFloat("_AlbedoAffectEmissive",1);
            m.SetFloat("_EmissiveExposureWeight",0);
            float gain=solid?0:Convection.Power;
            m.SetVector("_EmissiveColor",new Vector4(gain,gain,gain,1));
            if(!HDMaterial.ValidateMaterial(m)||!m.IsKeywordEnabled("_DOUBLESIDED_ON")||
               m.IsKeywordEnabled("_EMISSIVE_COLOR_MAP")||
               m.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT")==solid||
               !solid&&(m.renderQueue<2900||m.GetFloat("_ZWrite")>.5f))
                throw new InvalidDataException("Unsupported HDRP flow");
        }
        internal Layer(Transform parent,int layer,uint mask,EruptionMesh part,Shader shader,Texture2D map)
        {
            this.part=part;
            try
            {
                surface=new Material(shader);
                Style(surface,part.Pass,map);
                bool rocks=part.Pass==EruptionPass.Granite;
                node=new GameObject("Castigator "+part.Pass);
                node.hideFlags=HideFlags.HideAndDontSave;
                node.layer=layer;
                node.transform.SetParent(parent,false);
                node.SetActive(false);
                int n=part.Data.Length;
                points=new Il2CppStructArray<Vector3>(n);
                normals=new Il2CppStructArray<Vector3>(n);
                uv=new Il2CppStructArray<Vector2>(n);
                indices=new Il2CppStructArray<int>(part.Faces.Length);
                mesh=new Mesh();
                mesh.hideFlags=HideFlags.HideAndDontSave;
                mesh.name=node.name;
                mesh.MarkDynamic();
                node.AddComponent<MeshFilter>().sharedMesh=mesh;
                var render=node.AddComponent<MeshRenderer>();
                render.sharedMaterial=surface;
                render.receiveShadows=rocks;
                render.shadowCastingMode=rocks?ShadowCastingMode.On:ShadowCastingMode.Off;
                render.renderingLayerMask=mask;
                render.allowOcclusionWhenDynamic=false;
            }
            catch{Dispose();throw;}
        }

        internal bool Update(N.Vector3 eye)
        {
            if(part.Count==0||part.Used==0||!node){Hide();return false;}
            var v=points.AsSpan();var t=uv.AsSpan();var n=normals.AsSpan();
            for(int i=0;i<part.Count;i++)
            {
                ref readonly var a=ref part.Data[i];
                v[i]=V(a.Point-eye);
                n[i]=V(a.Normal);
                t[i]=new Vector2(a.UV.X,a.UV.Y);
            }
            part.Indices.CopyTo(indices.AsSpan());
            node.transform.SetPositionAndRotation(V(eye),Quaternion.identity);
            mesh.Clear(false);
            mesh.SetVertices(points,0,part.Count);
            mesh.SetUVs(0,uv,0,part.Count);
            mesh.SetNormals(normals,0,part.Count);
            mesh.SetTriangles(indices,0,part.Used,0,true,0);
            if(!active){node.SetActive(true);active=true;}
            return true;
        }

        internal void Hide(){if(active&&node)node.SetActive(false);active=false;}
        public void Dispose()
        {
            Hide();
            if(node)U.Destroy(node);
            if(mesh)U.Destroy(mesh);
            if(surface)U.Destroy(surface);
        }
    }
}
