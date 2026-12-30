using System;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using N=System.Numerics;
using U=UnityEngine.Object;

namespace Princeps.Transit;

// Private, local-only HDRP presentation. One active transparent mesh and no
// camera, colliders, listener, light, command buffer or global shader state.
internal sealed class RailSurface : IDisposable
{
    readonly GameObject node;
    readonly Transform body;
    readonly Material surface;
    readonly Mesh mesh;
    readonly Texture2D map,fine;
    readonly Il2CppStructArray<Vector2> ordinary,detail;
    readonly Il2CppStructArray<byte> zoom;
    bool magnified;
    readonly Il2CppStructArray<byte> rgba;
    readonly Il2CppStructArray<Vector3> positions;
    readonly bool plate;
    readonly int columns,rows;
    internal static Texture2D Texture(string name,int w,int h,bool light)
    {
        var t=new Texture2D(w,h,light?TextureFormat.RGBAHalf:TextureFormat.RGBA32,false,true);
        t.name=name;
        t.hideFlags=HideFlags.HideAndDontSave;
        t.wrapMode=TextureWrapMode.Clamp;
        t.filterMode=FilterMode.Bilinear;
        t.anisoLevel=0;
        return t;
    }
    internal static void Upload(Texture2D texture,Il2CppStructArray<byte> data)
    {
        texture.SetPixelData<byte>(data,0);
        texture.Apply(false,false);
    }
    static void Optional(Material m,string name,float value)
    {
        if(m.HasProperty(name))m.SetFloat(name,value);
    }
    static void Lit(Material m,Texture2D field)
    {
        m.hideFlags=HideFlags.HideAndDontSave;
        m.SetFloat("_SurfaceType",1);
        m.SetFloat("_BlendMode",1);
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
        Optional(m,"_EnableFogOnTransparent",0);
        Optional(m,"_TransparentSortPriority",2);
        if(!m.HasProperty("_AlbedoAffectEmissive")||!m.HasProperty("_EmissiveExposureWeight"))
            throw new InvalidDataException("Unsupported railgun light modulation");
        // Same albedo-linked path as the proven strike renderer. Keep
        // diffuse small so the sun adds as little as possible to the field.
        const float baseGain=1f/64,light=RailTone.Radiance/baseGain;
        m.SetFloat("_AlbedoAffectEmissive",1);
        m.SetFloat("_EmissiveExposureWeight",0);
        m.SetVector("_BaseColor",new Vector4(baseGain,baseGain,baseGain,1));
        m.SetTexture("_BaseColorMap",field);
        m.SetVector("_EmissiveColor",new Vector4(light,light,light,1));
        m.renderQueue=3002;
        if(!HDMaterial.ValidateMaterial(m)||!m.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT")||
            !m.IsKeywordEnabled("_DOUBLESIDED_ON")||m.IsKeywordEnabled("_EMISSIVE_COLOR_MAP")||
            m.GetFloat("_AlbedoAffectEmissive")<.999f||m.GetFloat("_EmissiveExposureWeight")>.001f||
            m.GetFloat("_BlendMode")!=1||m.renderQueue<2900||m.GetFloat("_ZWrite")>.5f)
            throw new InvalidDataException("Unsupported railgun transparency");
    }
    internal RailSurface(Shader shader,Transform parent,int layer,uint mask,bool broadside)
    {
        plate=broadside;
        int w=plate?RailBank.Width:RailField.Width,h=plate?RailBank.Height:RailField.Height;
        columns=plate?2:RailField.X/2+1;rows=plate?2:RailField.Y/2+1;
        string name=plate?"Bore transverse profile":"Bore optical depth";
        try
        {
            node=new GameObject(name);
            node.hideFlags=HideFlags.HideAndDontSave;
            node.SetActive(false);
            node.layer=layer;
            body=node.transform;
            body.SetParent(parent,false);
            map=Texture(name,w,h,true);
            rgba=new Il2CppStructArray<byte>(w*h*8);
            surface=new Material(shader);
            Lit(surface,map);
            int count=columns*rows;
            positions=new Il2CppStructArray<Vector3>(count);
            var normals=new Il2CppStructArray<Vector3>(count);
            ordinary=new Il2CppStructArray<Vector2>(count);
            if(!plate)
            {
                fine=Texture("Bore magnification",RailLens.Width,RailLens.Height,true);
                zoom=new Il2CppStructArray<byte>(RailLens.Bytes);
                detail=new Il2CppStructArray<Vector2>(count);
            }
            int[] indices=new int[6*(columns-1)*(rows-1)];
            var facing=plate?new Vector3(-1,0,0):new Vector3(0,0,-1);
            for(int j=0,cursor=0;j<rows;j++)
            for(int i=0;i<columns;i++)
            {
                var t=RailProjection.UV(plate,i,j);
                int k=i+j*columns;
                ordinary[k]=new Vector2(t.X,t.Y);
                if(!plate)
                {
                    var target=RailLens.UV(i,j);
                    detail[k]=new Vector2(target.X,target.Y);
                }
                normals[k]=facing;
                if(i+1==columns||j+1==rows)continue;
                indices[cursor++]=k;indices[cursor++]=k+columns;indices[cursor++]=k+1;
                indices[cursor++]=k+1;indices[cursor++]=k+columns;indices[cursor++]=k+columns+1;
            }
            mesh=new Mesh();
            mesh.name=name;
            mesh.hideFlags=HideFlags.HideAndDontSave;
            mesh.MarkDynamic();
            mesh.vertices=positions;mesh.uv=ordinary;mesh.normals=normals;
            mesh.triangles=(Il2CppStructArray<int>)indices;
            node.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=node.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=surface;
            renderer.renderingLayerMask=mask;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            renderer.allowOcclusionWhenDynamic=false;
        }
        catch{Dispose();throw;}
    }
    internal void Present(RailProjection source,in RailExposurePose pose)
    {
        var origin=plate?pose.Origin:pose.Eye;
        N.Quaternion rotation=plate?RailProjection.Basis(pose):N.Quaternion.Normalize(pose.View);
        body.SetPositionAndRotation(new Vector3(origin.X,origin.Y,origin.Z),new Quaternion(rotation.X,rotation.Y,rotation.Z,rotation.W));
        bool requested=!plate&&source.Magnified;
        if(source.Repaint||requested!=magnified)
        {
            if(requested)
            {
                source.PaintFine(zoom.AsSpan());
                Upload(fine,zoom);
            }
            else
            {
                source.Paint(rgba.AsSpan());
                Upload(map,rgba);
            }
        }
        if(magnified!=requested)
        {
            mesh.uv=requested?detail:ordinary;
            surface.SetTexture("_BaseColorMap",requested?fine:map);
            magnified=requested;
        }
        if(source.Moved)
        {
            var dst=positions.AsSpan();
            for(int y=0;y<rows;y++)
            for(int x=0;x<columns;x++)
            {
                var v=source.Point(x,y);
                dst[x+y*columns]=new Vector3(v.X,v.Y,v.Z);
            }
            mesh.vertices=positions;
            mesh.RecalculateBounds();
        }
        if(!node.activeSelf)node.SetActive(true);
    }
    internal void Hide(){if(node&&node.activeSelf)node.SetActive(false);}
    public void Dispose()
    {
        Hide();
        if(node)U.Destroy(node);
        if(mesh)U.Destroy(mesh);
        if(surface)U.Destroy(surface);
        if(map)U.Destroy(map);
        if(fine)U.Destroy(fine);
    }
}
