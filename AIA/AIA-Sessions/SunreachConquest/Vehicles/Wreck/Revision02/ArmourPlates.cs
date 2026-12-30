using System;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using U=UnityEngine.Object;

namespace Princeps.Transit;

public sealed partial class ArmourLoss
{
    readonly Mesh[] shells=new Mesh[Breakup.Capacity];
    readonly int[] interior=new int[Breakup.Capacity];

    void ReleasePlates()
    {
        for(int i=Breakup.Count;i<shells.Length;i++)
        {
            if(targets[i])U.Destroy(targets[i].gameObject);
            if(shells[i])U.Destroy(shells[i]);
            targets[i]=null;pieces[i]=null;shells[i]=null;
        }
    }

    // Reuse the exact material array order of the last passive view. The kit
    // has already uploaded and discarded its CPU meshes. Never read them back.
    void TryPlates(Func<string,Stream> open)
    {
        if(open==null)return;
        try
        {
            using var data=open(show.Ork?"KillBursta.cut":"Baneblade.cut");
            if(data!=null)show.Load(data,new Builder(this));
        }
        catch(Exception)
        {
            // Loss of one optional asset must not suppress the primary impact.
            // The original detached fittings and secondary plume still play.
            ReleasePlates();
        }
    }

    sealed class Builder:PlateBank.IView
    {
        readonly ArmourLoss set;
        Material[] assigned,plate,blade,stock;

        static Material[] Existing(Transform t)
        {
            var a=t.GetComponent<MeshRenderer>().sharedMaterials;
            var b=new Material[a.Length];
            for(int i=0;i<b.Length;i++)
            {
                b[i]=a[i];
                if(!b[i])throw new InvalidDataException("Missing vehicle material");
            }
            return b;
        }
        internal Builder(ArmourLoss owner)
        {
            set=owner;
            plate=Existing(owner.sources[0]);
            if(owner.show.Ork)blade=Existing(owner.sources[13]);
            if(plate.Length!=(owner.show.Ork?3:5)||owner.show.Ork&&blade.Length!=1)
                throw new InvalidDataException("Armour surface mapping");
        }

        public void Plate(int slot,int parent,int groups,ReadOnlySpan<float> data)
        {
            var mesh=set.shells[slot]=new Mesh();
            mesh.name="Torn armour "+slot;
            mesh.hideFlags=HideFlags.HideAndDontSave;
            int n=data.Length/8;
            var buffer=new Il2CppStructArray<Vector3>(n);
            var uv=new Il2CppStructArray<Vector2>(n);
            var p=buffer.AsSpan();
            var t=uv.AsSpan();
            for(int k=0,j=0;k<n;k++,j+=8)
            {
                p[k]=new Vector3(data[j],data[j+1],data[j+2]);
                t[k]=new Vector2(data[j+6],data[j+7]);
            }
            mesh.vertices=buffer;
            mesh.uv=uv;
            for(int k=0,j=3;k<n;k++,j+=8)p[k]=new Vector3(data[j],data[j+1],data[j+2]);
            mesh.normals=buffer;
            mesh.subMeshCount=groups;
            stock=parent==0?plate:blade;
            assigned=new Material[groups];
        }
        public void Faces(int slot,int group,int material,int[] indices)
        {
            if(material<0)
            {
                set.interior[slot]=group;
                material=set.show.Ork&&stock==plate?2:0;
            }
            assigned[group]=stock[material];
            set.shells[slot].SetTriangles((Il2CppStructArray<int>)indices,group);
        }
        public void Ready(int slot)
        {
            var mesh=set.shells[slot];
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            var node=set.New(set.set.transform,mesh.name);
            set.targets[slot]=node.transform;
            node.AddComponent<MeshFilter>().sharedMesh=mesh;
            var item=set.pieces[slot]=node.AddComponent<MeshRenderer>();
            item.sharedMaterials=new Il2CppReferenceArray<Material>(assigned);
            item.shadowCastingMode=ShadowCastingMode.On;
            item.receiveShadows=true;
            item.renderingLayerMask=set.renderingMask;
            item.allowOcclusionWhenDynamic=false;
            mesh.UploadMeshData(true);
            assigned=null;
        }
    }
}
