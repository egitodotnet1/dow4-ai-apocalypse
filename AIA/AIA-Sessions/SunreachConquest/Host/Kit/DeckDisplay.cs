using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Princeps.Transit;
using static Princeps.Transit.TransportData;
using static Princeps.Sunreach.Metric;
using Vendor=UnityEngine.Object;

namespace Princeps.Sunreach;

// The actual crew, FOV, collisions, targeting and sound are all owned by
// the host. This object owns only its passive art and its bone transforms.
internal sealed class DeckDisplay:IDisposable
{
    internal const int Stages=8;
    readonly List<Vendor> owned=new();
    readonly Transform anchor,near,far;
    readonly Material steel,canopy;
    readonly Texture2D[] skins=new Texture2D[4];
    readonly Transform[] driven=new Transform[DeckGyro.Count],pedestal=new Transform[4];
    readonly DeckGyro gyro=new();
    readonly uint mask;
    Material trim;
    DeckBook data;
    bool disposed,shown;
    int next;
    internal bool Built=>!disposed&&next==Stages;
    internal HelmSeat Seat{get;private set;}

    static void Require(bool ok)
    {
        if(!ok)throw new InvalidDataException("Flight deck presentation");
    }
    T Keep<T>(T part) where T:Vendor
    {
        owned.Add(part);part.hideFlags=HideFlags.HideAndDontSave;return part;
    }

    internal DeckDisplay(DeckBook source,Transform parent,Material finish,Material shell,uint renderingLayerMask)
    {
        Require(parent&&finish&&shell&&source!=null);
        data=source;steel=finish;canopy=shell;mask=renderingLayerMask;
        try
        {
            anchor=Item(parent,"Pilot station");
            anchor.gameObject.SetActive(false);
            near=Item(anchor,"Instruments");
            far=Item(anchor,"Outer housing");
            near.gameObject.SetActive(false);
        }
        catch{Dispose();throw;}
    }
    void Upload(int k)
    {
        int width=k==0?2048:1024;
        var t=skins[k]=Keep(new Texture2D(width,width,TextureFormat.BC7,true,k==1||k==2));
        Require(t&&t.mipmapCount==(k==0?12:11)&&t.format==TextureFormat.BC7);
        t.name="Flight deck "+k;
        t.filterMode=FilterMode.Trilinear;
        t.wrapMode=TextureWrapMode.Clamp;
        t.anisoLevel=8;
        t.mipMapBias=-.24f;
        var array=new Il2CppStructArray<byte>(data.Maps[k].Length);
        data.Maps[k].AsSpan().CopyTo(array.AsSpan());
        t.LoadRawTextureData(array);t.Apply(false,true);
    }
    static void Set(Material m,string name,float value)
    {
        if(m.HasProperty(name))m.SetFloat(name,value);
    }
    void Paint()
    {
        trim=Keep(new Material(steel.shader));
        var m=trim;
        m.name="Aeronautica | Machined instruments";
        string[] keys={"_BaseColorMap","_MaskMap","_NormalMap","_EmissiveColorMap"};
        for(int i=0;i<4;i++)
        {
            Require(m.HasProperty(keys[i])&&skins[i]);
            m.SetTexture(keys[i],skins[i]);
        }
        Set(m,"_SurfaceType",0);Set(m,"_DoubleSidedEnable",1);
        Set(m,"_AlphaCutoffEnable",0);Set(m,"_NormalMapSpace",0);
        Set(m,"_NormalScale",1);Set(m,"_AORemapMin",0);Set(m,"_AORemapMax",1);
        Set(m,"_MetallicRemapMin",0);Set(m,"_MetallicRemapMax",1);
        Set(m,"_SmoothnessRemapMin",0);Set(m,"_SmoothnessRemapMax",1);
        m.SetVector("_BaseColor",new Vector4(1.019f,1.018f,1.01f,1));
        Set(m,"_UVEmissive",0);Set(m,"_EmissiveExposureWeight",0);
        Set(m,"_AlbedoAffectEmissive",0);
        if(m.HasProperty("_UVMappingMaskEmissive"))m.SetVector("_UVMappingMaskEmissive",new Vector4(1,0,0,0));
        // The emission sheet has black backgrounds. No ambient white fill.
        m.SetVector("_EmissiveColor",new Vector4(.815f,.819f,.786f,1));
        Require(HDMaterial.ValidateMaterial(m)&&m.IsKeywordEnabled("_MASKMAP")&&
            m.IsKeywordEnabled("_NORMALMAP")&&m.IsKeywordEnabled("_DOUBLESIDED_ON")&&
            !m.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"));
    }

    Mesh Model(string name,SpanGroup[] parts,Transform[] hooks=null)
    {
        int n=0,m=0;
        foreach(var part in parts){n+=part.Vertices.Length/8;m+=part.Faces.Length;}
        Require(n>0&&n<=65534&&m>0);
        var mesh=Keep(new Mesh());
        mesh.name=name;
        var pos=new Vector3[n];var normals=new Vector3[n];
        var uv=new Vector2[n];var faces=new int[m];
        var weights=hooks!=null?new BoneWeight[n]:null;
        var detail=parts[0].Finish==0?new Vector2[n]:null;
        int count=0,index=0;
        for(int i=0;i<parts.Length;i++)
        {
            var part=parts[i];
            foreach(int j in part.Faces)faces[index++]=count+j;
            var a=part.Vertices;
            for(int j=0;j<a.Length;j+=8)
            {
                var p=pos[count]=new Vector3(a[j],a[j+1],a[j+2]);
                var nor=normals[count]=new Vector3(a[j+3],a[j+4],a[j+5]);
                uv[count]=new Vector2(a[j+6],a[j+7]);
                if(detail!=null)
                {
                    float x=Math.Abs(nor.x),y=Math.Abs(nor.y),z=Math.Abs(nor.z);
                    detail[count]=new Vector2(x>y&&x>z?p.z:p.x,y>x&&y>z?p.z:p.y)*.46f;
                }
                if(weights!=null)weights[count]=new BoneWeight{boneIndex0=i,weight0=1};
                count++;
            }
        }
        mesh.vertices=pos;mesh.normals=normals;mesh.uv=uv;
        if(detail!=null)mesh.uv2=detail;
        if(weights!=null)
        {
            var bind=new Matrix4x4[parts.Length];Array.Fill(bind,Matrix4x4.identity);
            mesh.bindposes=bind;mesh.boneWeights=weights;
        }
        mesh.triangles=faces;mesh.RecalculateTangents();mesh.RecalculateBounds();
        Require(mesh.vertexCount==n);
        mesh.UploadMeshData(true);
        return mesh;
    }
    void PaintItem(Renderer r,Material m,bool shadows)
    {
        r.sharedMaterial=m;r.renderingLayerMask=mask;
        r.shadowCastingMode=shadows?ShadowCastingMode.TwoSided:ShadowCastingMode.Off;
        r.receiveShadows=shadows;
        r.allowOcclusionWhenDynamic=false;
    }
    void Static(Transform parent,string label,SpanGroup part,Material m,bool shadows=true)
    {
        var frame=Item(parent,label);
        var mesh=Model(label,new[]{part});
        frame.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
        PaintItem(frame.gameObject.AddComponent<MeshRenderer>(),m,shadows);
    }
    void Moving(string label,SpanGroup[] parts,Transform[] links,Material m,bool ball)
    {
        var frame=Item(near,label);
        var palette=new Il2CppReferenceArray<Transform>(links.Length);
        for(int i=0;i<links.Length;i++)
        {
            var p=frame;
            if(ball&&i==DeckGyro.Ball)
            {
                // Nonuniform depth compression follows rotation.
                p=Item(frame,"Gyro face");
                p.localPosition=new Vector3(0,5.094f,9.79765f);
                p.localScale=Point(DeckGyro.Dome);
            }
            palette[i]=links[i]=Item(p,"Link "+i);
        }
        var mesh=Model(label,parts,links);
        var draw=frame.gameObject.AddComponent<SkinnedMeshRenderer>();
        draw.sharedMesh=mesh;
        draw.bones=palette;draw.rootBone=frame;
        draw.quality=SkinQuality.Bone1;
        draw.localBounds=new Bounds(new(0,4.9f,7.57f),new(2.6f,1.7f,5.88f));
        draw.updateWhenOffscreen=false;
        PaintItem(draw,m,true);
    }
    internal void Stage(int i)
    {
        Require(i==next&&!disposed&&i<Stages);
        if(i<4)Upload(i);
        if(i==4)Paint();
        if(i==5)Static(near,"Coaming and ladder",data.Station,trim);
        if(i==6)
        {
            Moving("Gyro and readings",data.Movement,driven,trim,true);
            Moving("Controls and pedals",data.Hands,pedestal,steel,false);
        }
        if(i==7)
        {
            Static(near,"Combiner",data.Sight,canopy,false);
            Static(far,"Housing",data.Reduced,trim);
            Seat=new HelmSeat(near,mask,data.Fits);
        }
        next++;
    }
    internal SpanGroup View(SpanGroup original)=>Built&&data!=null?data.View(original):original;
    internal void Seal()
    {
        Require(Built);data=null;anchor.gameObject.SetActive(true);
    }
    static void Set(Transform node,in HelmLink link)
        =>node.SetLocalPositionAndRotation(Point(link.Offset),Spin(link.Rotation));
    internal void Draw(bool close,in DeckSignal signal)
    {
        if(!Built)return;
        if(shown!=close)
        {
            shown=close;
            near.gameObject.SetActive(close);far.gameObject.SetActive(!close);
        }
        if(!close){Seat.Hide();return;}
        var pilot=Seat.Motion;
        if(!gyro.Update(signal,pilot)){Seat.Hide();return;}
        driven[0].localRotation=Spin(gyro.Links[0].Rotation);
        for(int i=1;i<driven.Length;i++)Set(driven[i],gyro.Links[i]);
        for(int i=0;i<2;i++)
        {
            Set(pedestal[i],gyro.Links[DeckGyro.CyclicLeft+i]);
            pedestal[2+i].localPosition=pilot!=null?Point(pilot.Pedal(i)):Vector3.zero;
        }
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;data=null;
        Seat?.Dispose();Seat=null;
        if(anchor){anchor.gameObject.SetActive(false);Vendor.Destroy(anchor.gameObject);}
        foreach(var item in owned)if(item)Vendor.Destroy(item);
        owned.Clear();Array.Clear(skins,0,4);
    }
}
