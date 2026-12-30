using System;
using Princeps.Field;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Princeps.Ground;

internal sealed partial class OriginRig
{
    sealed class Load
    {
        internal readonly GameObject Root;
        internal GameObject Box,Discard;
        internal Transform Action,Butt;
        internal Load(GameObject root)
        {
            Root=root;
            Root.SetActive(false);
        }
    }

    GameObject ShowMesh(Transform parent,string name,Mesh m,params Material[] paint)
    {
        var part=Node(name,parent);
        part.AddComponent<MeshFilter>().sharedMesh=m;
        var draw=part.AddComponent<MeshRenderer>();
        var items=new Il2CppReferenceArray<Material>(paint.Length);
        for(int i=0;i<items.Length;i++)items[i]=paint[i];
        draw.sharedMaterials=items;
        draw.renderingLayerMask=Puppet.InfantryLayer;
        draw.shadowCastingMode=ShadowCastingMode.Off;
        draw.receiveShadows=true;
        draw.motionVectorGenerationMode=MotionVectorGenerationMode.Object;
        return part;
    }

    Load Gun(OriginArt.Panel p,Material paint)
    {
        var result=new Load(Node(p.Name,frame));
        var root=result.Root.transform;
        Mesh Part(Hardware k)=>Geometry(p,Fittings21.Faces(p,k),p.Name+" "+k);
        ShowMesh(root,"Receiver",Part(Hardware.Frame),paint);
        if(p.Name=="Rifle")result.Butt=ShowMesh(root,"Stock",Part(Hardware.Butt),paint).transform;
        result.Action=ShowMesh(root,"Action",Part(Hardware.Action),paint).transform;
        var magazine=Part(Hardware.Magazine);
        result.Box=ShowMesh(root,"Magazine",magazine,paint);
        result.Discard=ShowMesh(root,"Released magazine",magazine,paint);
        result.Discard.SetActive(false);
        return result;
    }

    Load Knife(OriginArt.Panel p)
    {
        var knife=new Load(Node("Dagger",frame));
        var parent=knife.Root.transform;
        var mesh=Geometry(p,Fittings21.Faces(p,Hardware.Hilt),"Hilt");
        Place(ShowMesh(parent,"Grip",mesh,cloth).transform,Fittings21.Hilt);
        var blade=new Stiletto();
        var steel=owned.Keep(new Mesh());
        int n=blade.Points.Count;
        var v=new Vector3[n];var normal=new Vector3[n];var uv=new Vector2[n];
        for(int i=0;i<n;i++)
        {
            v[i]=blade.Points[i].U();
            normal[i]=blade.Normals[i].U();
            uv[i]=new Vector2(blade.UV[i].X,blade.UV[i].Y);
        }
        steel.name="Officio blade";
        steel.vertices=v;steel.normals=normal;steel.uv=uv;
        steel.subMeshCount=3;
        Il2CppStructArray<int> flat=blade.Flat.ToArray(),edge=blade.Edge.ToArray(),groove=blade.Fuller.ToArray();
        steel.SetTriangles(flat,0,false);
        steel.SetTriangles(edge,1,false);
        steel.SetTriangles(groove,2,false);
        steel.RecalculateBounds();steel.RecalculateTangents();
        ShowMesh(parent,"Point",steel,
            owned.Surface("Steel",new(.55f,.614f,.67f,1),.59f,.62f,owned.Brushing()),
            owned.Surface("Hone",new(.89f,.88f,.852f,1),.58f,.79f),
            owned.Surface("Fuller",new(.106f,.119f,.14f,1),.56f,.46f));
        return knife;
    }
}
