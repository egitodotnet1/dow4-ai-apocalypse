using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Princeps.Transit;
using static Princeps.Sunreach.Metric;
using N=System.Numerics;
using U=UnityEngine.Object;

namespace Princeps.Sunreach;

// Staged on the main thread. The source arrays were read on the city's worker.
// The pilot, cabin, ground view and RTS all look at the very same vehicle.
internal sealed partial class LandingCraft : IDisposable
{
    readonly Transform root,detailed,distant;
    readonly Transform[] group=new Transform[17];
    readonly Material[] surface=new Material[10];
    readonly List<U> parts=new();
    readonly Shader shader;
    readonly Ferry ferry;
    TransportData source;
    int made;
    bool close,started;
    internal int Batches {get;}
    internal int Done=>made;
    internal Transform Root=>root;
    internal bool Close=>close;
    internal int Transitions {get;private set;}

    internal LandingCraft(TransportData art,StationArt panels,Ferry service,int layer,Material plate,Extra fitting=null)
    {
        ferry=service;
        source=art;
        if(panels.Stations?.Length!=5)throw new InvalidDataException("Pilot stations");
        panelArt=panels;
        stock=fitting;this.plate=plate;
        shifts=stock==null?0:3+DeckDisplay.Stages;
        Batches=art.Skin.Length+9+panels.Stations.Length+shifts;
        shader=Shader.Find("HDRP/Lit");
        if(!shader||!plate)throw new InvalidDataException("Flight materials");
        root=Item(null,"Valkyrie");
        try
        {
            root.gameObject.layer=layer;
            root.gameObject.SetActive(false);
            detailed=Item(root,"Deck");
            distant=Item(root,"March");
            for(int i=0;i<group.Length;i++)group[i]=Item(detailed,"Station "+i);
            surface[0]=plate;
        }
        catch{Dispose();throw;}
    }

    internal void Stage()
    {
        if(made>=Batches)return;
        if(made<8)Paint(made+1);
        else if(made<8+shifts)StageCabin(made-8);
        else if(made<8+shifts+source.Skin.Length)Attach(source.Skin[made-8-shifts]);
        else StageStation(made-8-shifts-source.Skin.Length);
        if(++made==Batches)
        {
            FinishCabin();
            source=null;
            panelArt=null;
            Update(ferry.Air.Feet,false);
            root.gameObject.SetActive(true);
        }
    }

    void Paint(int slot)
    {
        var m=surface[slot]=new Material(shader);
        parts.Add(m);
        m.name="Valkyrie "+slot;
        m.hideFlags=HideFlags.HideAndDontSave;
        m.SetFloat("_DoubleSidedEnable",1);
        m.SetFloat("_AlphaCutoffEnable",0);
        bool glass=slot==6;
        m.SetFloat("_SurfaceType",glass?1:0);
        if(glass)
        {
            m.SetVector("_BaseColor",new Vector4(.107f,.217f,.244f,.165f));
            m.SetFloat("_BlendMode",0);
            m.SetFloat("_ZWrite",0);
            if(m.HasProperty("_TransparentZWrite"))m.SetFloat("_TransparentZWrite",0);
            if(m.HasProperty("_TransparentDepthPrepassEnable"))m.SetFloat("_TransparentDepthPrepassEnable",0);
            if(m.HasProperty("_TransparentDepthPostpassEnable"))m.SetFloat("_TransparentDepthPostpassEnable",0);
            m.renderQueue=3000;
        }
        else
        {
            var a=slot==9?panelArt.Paint:source.Paint[slot];
            if(a==null)throw new InvalidDataException("Missing airframe livery");
            var skin=TryPaint(slot,a);
            if(!skin)
            {
                skin=new Texture2D(a.Size,a.Height,TextureFormat.RGBA32,true,false);
                parts.Add(skin);
                Il2CppStructArray<byte> pixels=a.Rgba;
                skin.SetPixelData<byte>(pixels,0,0);
                skin.Apply(true,true);
            }
            else parts.Add(skin);
            skin.name=m.name+" paint";
            skin.hideFlags=HideFlags.HideAndDontSave;
            skin.filterMode=FilterMode.Trilinear;
            skin.wrapMode=TextureWrapMode.Repeat;
            skin.anisoLevel=8;
            skin.mipMapBias=-.23f;
            m.SetTexture("_BaseColorMap",skin);
            m.SetVector("_BaseColor",new Vector4(.85f,.87f,.91f,1));
            m.SetVector("_EmissiveColor",new Vector4(.057f,.064f,.074f,1));
            if(m.HasProperty("_AlbedoAffectEmissive"))
            {
                m.SetFloat("_AlbedoAffectEmissive",1);
                // Only the transport skin. The dark underside falls to zero
                // in direct desert light without a little bounce off the sand.
                if(slot==1&&m.HasProperty("_EmissiveExposureWeight"))
                {
                    m.SetFloat("_EmissiveExposureWeight",0);
                    m.SetVector("_EmissiveColor",new Vector4(.24f,.236f,.222f,1));
                }
            }
        }
        if(slot==9)PaintInstruments(m);
        m.SetFloat("_Metallic",glass?.04f:slot==7?.139f:.315f);
        m.SetFloat("_Smoothness",glass?.863f:slot==7?.196f:.358f);
        if(!HDMaterial.ValidateMaterial(m)||!m.IsKeywordEnabled("_DOUBLESIDED_ON")
           || glass!=m.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"))
            throw new InvalidDataException("Flight shader "+slot);
    }

    Transform Attach(TransportData.SpanGroup b,Transform mount=null)
    {
        var original=b;
        if(Installed)b=bridge.View(b);
        var parent=mount??(b.Finish==8?distant:group[b.Group]);
        var node=Item(parent,"Flight "+b.Group+"."+b.Finish);
        var mesh=new Mesh();
        parts.Add(mesh);
        if(b.Group==9&&b.Finish==7)packForm=mesh;
        if(b.Group==9&&b.Finish==0)packBuckle=mesh;
        mesh.name=node.name;
        mesh.hideFlags=HideFlags.HideAndDontSave;
        var v=b.Vertices;
        int n=v.Length/8;
        if(n>65000)mesh.indexFormat=IndexFormat.UInt32;
        var p=new Vector3[n];var normals=new Vector3[n];var uv=new Vector2[n];
        var grain=b.Finish==0?new Vector2[n]:null;
        for(int i=0;i<n;i++)
        {
            int j=i*8;
            p[i]=new Vector3(v[j],v[j+1],v[j+2]);
            normals[i]=new Vector3(v[j+3],v[j+4],v[j+5]);
            uv[i]=new Vector2(v[j+6],v[j+7]);
            if(grain!=null)
            {
                float x=Math.Abs(v[j+3]),y=Math.Abs(v[j+4]),z=Math.Abs(v[j+5]);
                grain[i]=new Vector2(x>y&&x>z?v[j+2]:v[j],y>x&&y>z?v[j+2]:v[j+1])*.46f;
            }
        }
        FitUv(original,b,uv);
        mesh.vertices=p;mesh.normals=normals;mesh.uv=uv;
        if(grain!=null)mesh.uv2=grain;
        mesh.triangles=b.Faces;
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        var item=node.gameObject;
        item.AddComponent<MeshFilter>().sharedMesh=mesh;
        var draw=item.AddComponent<MeshRenderer>();
        draw.sharedMaterial=b.Finish==0&&b.Group>=7?plate:surface[b.Finish];
        draw.shadowCastingMode=b.Finish==6?ShadowCastingMode.Off:ShadowCastingMode.TwoSided;
        draw.allowOcclusionWhenDynamic=false;
        draw.receiveShadows=true;
        if(!draw.sharedMaterial||mesh.vertexCount!=n)throw new InvalidDataException("Airframe attach");
        return node;
    }

    internal void Update(N.Vector3 eye,bool seat)
    {
        var state=ferry.Air;
        root.SetPositionAndRotation(Point(state.Feet),Spin(state.Rotation));
        bool show=seat||N.Vector3.DistanceSquared(eye,state.Feet)<(close?194*194:163*163);
        if(!started||show!=close)
        {
            close=show;
            detailed.gameObject.SetActive(show);
            distant.gameObject.SetActive(!show);
            Transitions++;
            started=true;
        }
        if(!close){if(Installed)Operator.Hide();return;}
        ReadDials(eye,seat);
        ShowCabin(panelShown);
        var hold=ferry.Hold;
        for(int i=1;i<=6;i++)
        {
            hold.Part(i,out var p,out var q);
            group[i].localPosition=Point(p);
            group[i].localRotation=Spin(q);
        }
        for(int i=0;i<8;i++)
        {
            var pack=group[9+i].gameObject;
            if(pack.activeSelf!=hold.Has(i))pack.SetActive(hold.Has(i));
        }
    }

    public void Dispose()
    {
        RestoreCabin();
        if(squadCanopy){squadCanopy.gameObject.SetActive(false);U.Destroy(squadCanopy.gameObject);}
        if(squadPack){squadPack.gameObject.SetActive(false);U.Destroy(squadPack.gameObject);}
        if(parachute){parachute.gameObject.SetActive(false);U.Destroy(parachute.gameObject);}
        if(pack){pack.gameObject.SetActive(false);U.Destroy(pack.gameObject);}
        if(root){root.gameObject.SetActive(false);U.Destroy(root.gameObject);}
        foreach(var asset in parts)if(asset)U.Destroy(asset);
        parts.Clear();
    }
}
