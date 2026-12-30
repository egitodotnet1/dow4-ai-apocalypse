using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using N=System.Numerics;
using U=UnityEngine.Object;
using Princeps.Transit;
using static Princeps.Sunreach.Metric;

namespace Princeps.Sunreach;

// Mesh, bind transforms and materials are shared. Every soldier keeps the
// same skeleton through queue, ramp, crossing, fire and incapacitation.
internal sealed class BoardingParty:IDisposable
{
    internal sealed class Member:PartyPose
    {
        internal readonly Transform Figure;
        internal readonly Transform[] Palette;
        internal bool Shown;
        internal int Updates;

        internal Member(Marine man,InfantrySkin rig,Transform transport,Mesh model,Material coat):base(man,rig)
        {
            Figure=Item(transport,(rig.Regular?"Cadian ":man.Side==1?"Tempestus ":"Kommando ")+(1+man.Slot/2));
            Figure.gameObject.SetActive(false);
            Palette=new Transform[rig.Joints];
            var bones=new Il2CppReferenceArray<Transform>(rig.Joints);
            for(int k=0;k<Palette.Length;k++)bones[k]=Palette[k]=Item(Figure,"Joint "+k);
            var skin=Item(Figure,"Equipment").gameObject.AddComponent<SkinnedMeshRenderer>();
            skin.bones=bones;
            skin.rootBone=Figure;
            skin.sharedMaterial=coat;
            skin.sharedMesh=model;
            skin.localBounds=new Bounds(Vector3.up,new Vector3(4.6f,4.4f,5.2f));
            skin.quality=SkinQuality.Bone4;
            skin.allowOcclusionWhenDynamic=false;
            skin.shadowCastingMode=ShadowCastingMode.TwoSided;
            skin.receiveShadows=true;
            skin.updateWhenOffscreen=false;
            skin.skinnedMotionVectors=true;
            skin.motionVectorGenerationMode=MotionVectorGenerationMode.Object;
            if(skin.bones.Length!=Palette.Length||!skin.sharedMesh||!skin.sharedMaterial)
                throw new InvalidDataException("Landing party rig");
        }

        internal void Hide()
        {
            if(!Shown)return;
            Figure.gameObject.SetActive(false);
            Shown=false;
        }

        internal void Render(Front site,Airlift carrier,Passenger passenger,N.Vector3 eye,float dt)
        {
            if(!Solve(site,carrier,passenger,eye,dt,Shown)){Hide();return;}
            float range=Range;
            bool airborne=Flying;
            float age=TouchAge;
            var m=Soldier;
            Figure.SetPositionAndRotation(Point(Position),Spin(Rotation));
            if(!Shown||airborne||age<1.45f||m.Elevated.Strength>0||range<51*51||Updates%(range<100*100?2:4)==0)
            {
                var rest=Motion.Skin.Rest;
                for(int j=0;j<Palette.Length;j++)
                {
                    var pose=Motion.Bones[j];
                    Palette[j].SetLocalPositionAndRotation(Point(pose.Offset(rest[j])),Spin(pose.Turn));
                }
            }
            if(!Shown){Shown=true;Figure.gameObject.SetActive(true);}
            Updates++;
        }

        internal N.Vector3 Muzzle=>Position+N.Vector3.Transform(Motion.Muzzle,Rotation);
    }

    internal readonly Front Field;
    internal readonly Member[] Men=new Member[Boarders.Slots-1];
    readonly Transform root;
    readonly List<U> owned=new();
    readonly Material[] colours=new Material[3];
    // The station uses the existing livery without taking any gameplay member.
    internal Material PilotCoat=>colours[2];
    readonly Member[] spare=new Member[Boarders.Capacity];
    readonly Mesh[] bodies=new Mesh[3];
    readonly Passenger[] manifest=new Passenger[Boarders.Slots-1];
    internal int Drawn {get;private set;}
    internal int Done {get;private set;}
    internal int Batches=>Men.Length+spare.Length+6;
    internal int Peak {get;private set;}
    internal int SeenGuard {get;private set;}
    internal int SeenOrks {get;private set;}
    internal BoardingParty(Front field,int layer)
    {
        Field=field;
        root=Item(null,"Sunreach landing parties");
        root.gameObject.layer=layer;
    }

    T Keep<T>(T item) where T:U
    {
        owned.Add(item);
        item.hideFlags=HideFlags.HideAndDontSave;
        return item;
    }

    Texture2D Paint(InfantrySkin.TextureSheet sheet,string tag,bool normal)
    {
        var tex=Keep(new Texture2D(sheet.Width,sheet.Height,TextureFormat.RGBA32,true,normal));
        tex.name=tag;
        Il2CppStructArray<byte> pixels=sheet.Pixels;
        tex.SetPixelData<byte>(pixels,0,0);
        tex.Apply(true,true);
        tex.wrapMode=TextureWrapMode.Repeat;
        tex.filterMode=FilterMode.Trilinear;
        tex.anisoLevel=4;
        tex.mipMapBias=-.18f;
        return tex;
    }

    Material Livery(InfantrySkin rig,int side)
    {
        var shader=Shader.Find("HDRP/Lit");
        if(!shader)throw new InvalidDataException("Missing landing party shader");
        var mat=Keep(new Material(shader));
        mat.name=rig.Regular?"Cadian":side>0?"Tempestus":"Kommando";
        mat.SetTexture("_BaseColorMap",Paint(rig.Maps[0],mat.name+" cloth",false));
        mat.SetTexture("_NormalMap",Paint(rig.Maps[1],mat.name+" normal",true));
        mat.SetFloat("_NormalMapSpace",0);
        mat.SetFloat("_NormalScale",.74f);
        mat.SetFloat("_DoubleSidedEnable",1);
        mat.SetFloat("_AlphaCutoffEnable",0);
        mat.SetFloat("_SurfaceType",0);
        mat.SetVector("_BaseColor",new Vector4(1,1,1,1));
        mat.SetVector("_EmissiveColor",new Vector4(.054f,.055f,.064f,1));
        if(mat.HasProperty("_AlbedoAffectEmissive"))mat.SetFloat("_AlbedoAffectEmissive",1);
        mat.SetFloat("_Metallic",side>0?.20f:.12f);
        mat.SetFloat("_Smoothness",side>0?.33f:.26f);
        if(!HDMaterial.ValidateMaterial(mat))throw new InvalidDataException("Infantry livery");
        return mat;
    }

    Mesh Body(InfantrySkin rig,string title)
    {
        var mesh=Keep(new Mesh());
        mesh.name=title;
        int count=rig.Position.Length;
        var point=new Vector3[count];var normal=new Vector3[count];
        var uv=new Vector2[count];
        var skin=new BoneWeight[count];
        var index=rig.Indices;
        for(int i=0;i<count;i++)
        {
            point[i]=Point(rig.Position[i]);
            normal[i]=Point(rig.Normal[i]);
            uv[i]=new(rig.UV[i].X,rig.UV[i].Y);
            var w=rig.Influence[i];
            skin[i]=new BoneWeight{boneIndex0=index[4*i],boneIndex1=index[4*i+1],boneIndex2=index[4*i+2],
                boneIndex3=index[4*i+3],weight0=w.X,weight1=w.Y,weight2=w.Z,weight3=w.W};
        }
        var bind=new Matrix4x4[rig.Joints];
        for(int i=0;i<bind.Length;i++)bind[i]=Matrix4x4.identity;
        mesh.vertices=point;mesh.normals=normal;mesh.uv=uv;
        Il2CppStructArray<int> all=rig.Triangles;
        mesh.SetTriangles(all,0,false);
        mesh.bindposes=bind;
        mesh.boneWeights=skin;
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        if(mesh.vertexCount!=count)throw new InvalidDataException("Soldier geometry lost");
        return mesh;
    }

    internal void Stage()
    {
        if(Done>=Batches)return;
        int index=Done%3;
        if(Done>=6)
        {
            int k=Done-6;
            bool relief=k>=Men.Length;
            int slot=relief?(k-Men.Length)*2:k;
            index=relief?2:slot&1;
            var art=index==2?Field.Models.Cadian:Field.Models.Get(index==0?1:-1);
            var body=new Member(Field.Infantry.Roster[slot],art,root,bodies[index],colours[index]);
            if(relief)spare[slot/2]=body;
            else Men[slot]=body;
        }
        else
        {
            int side=index==1?-1:1;
            var art=index==2?Field.Models.Cadian:Field.Models.Get(side);
            if(Done<3)colours[index]=Livery(art,side);
            else bodies[index]=Body(art,colours[index].name);
        }
        Done++;
    }

    void Load(Airlift service)
    {
        foreach(var p in service.Seats)if(p.Present)manifest[p.Unit.Slot]=p;
    }
    internal void Tick(N.Vector3 eye,float dt,bool enemyInView)
    {
        Array.Clear(manifest,0,manifest.Length);
        Load(Field.West);Load(Field.East);
        int a=0,b=0;
        for(int i=0;i<Men.Length;i++)
        {
            var man=Men[i];
            if((i&1)==0)
            {
                int member=Field.West.InAir==man.Soldier?0:manifest[i]?.Member??man.Soldier.Native;
                if((member>0)!=man.Motion.Skin.Regular)
                {
                    man.Hide();
                    var next=spare[i/2];
                    spare[i/2]=man;
                    Men[i]=man=next;
                }
            }
            if((i&1)!=0&&(manifest[i]!=null||Field.East.InAir==man.Soldier)&&!enemyInView){man.Hide();continue;}
            man.Render(Field,(i&1)==0?Field.West:Field.East,manifest[i],eye,dt);
            if(man.Shown){if((i&1)==0)a++;else b++;}
        }
        SeenGuard=Math.Max(SeenGuard,a);
        SeenOrks=Math.Max(SeenOrks,b);
        Drawn=a+b;
        Peak=Math.Max(Peak,Drawn);
    }

    public void Dispose()
    {
        if(root){root.gameObject.SetActive(false);U.Destroy(root.gameObject);}
        for(int i=owned.Count-1;i>=0;i--)if(owned[i])U.Destroy(owned[i]);
        owned.Clear();
    }
}
