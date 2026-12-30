using System;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using U=UnityEngine.Object;

namespace Princeps.Transit;

public sealed partial class ArmourLoss
{
    static Material Find(Transform parent,string child)
    {
        var part=parent.Find(child);
        if(!part)return null;
        var r=part.GetComponent<MeshRenderer>();
        if(!r)return null;
        return r.sharedMaterial;
    }

    void TryBatches(Transform parent,Func<string,Stream> open)
    {
        if(!parent||open==null)return;
        try
        {
            var light=Find(parent,"Discharge");
            var smoke=Find(parent,"Impact");
            if(!light||!smoke||!light.HasProperty("_BaseColorMap")||!smoke.HasProperty("_BaseColorMap"))return;
            var texture=light.GetTexture("_BaseColorMap");
            if(!texture||texture.width!=1024||texture.height!=1024||
                texture!=smoke.GetTexture("_BaseColorMap"))return;
            var pages=Layout(open);
            flash=new Batch(this,light,pages,cloud.Hot.Length,"Burning fragments");
            dust=new Batch(this,smoke,pages,cloud.Cold.Length,"Settling sand");
        }
        catch(Exception)
        {
            flash?.Dispose();dust?.Dispose();
            flash=null;dust=null;
        }
    }

    // Only read the atlas rectangle headers. The original Strike texture retains
    // the host's alpha fix, sampler, colour space and depth-tested HDRP shading.
    static Vector4[] Layout(Func<string,Stream> load)
    {
        using var file=new BinaryReader(load("Strike.fx"));
        if(System.Text.Encoding.ASCII.GetString(file.ReadBytes(8))!="AIASTK01"||
            file.ReadInt32()!=129||file.ReadInt32()!=1024)throw new InvalidDataException("Strike layout");
        var rects=new Vector4[129];
        byte[] scratch=new byte[4096];
        int total=0;
        for(int i=0;i<rects.Length;i++)
        {
            int x=file.ReadUInt16(),y=file.ReadUInt16(),n=file.ReadInt32();
            if(n<19||n>180000||(total+=n)>4400000)throw new InvalidDataException("Strike span");
            int pos=0;
            while(pos<n)
            {
                int next=pos<18?18:Math.Min(pos+scratch.Length,n);
                int used=0;
                while(pos<next)
                {
                    int k=file.Read(scratch,used,next-pos);
                    if(k<1)throw new EndOfStreamException();
                    pos+=k;used+=k;
                }
                if(pos!=18)continue;
                int w=scratch[12]+256*scratch[13],h=scratch[14]+256*scratch[15];
                if(w<2||w>256||h<2||h>256||x+w>1024||y+h>1024)throw new InvalidDataException("Strike page");
                rects[i]=new Vector4(x+.51f,y+.51f,x+w-.51f,y+h-.51f)/1024;
            }
        }
        return rects;
    }

    sealed class Batch : IDisposable
    {
        readonly GameObject node;
        readonly Material borrowed;
        readonly Mesh mesh;
        readonly Il2CppStructArray<Vector3> vertices,normals;
        readonly Il2CppStructArray<Vector2> uv;
        readonly Vector4[] rects;
        int previous;
        internal Batch(ArmourLoss owner,Material mat,Vector4[] pages,int count,string name)
        {
            try
            {
                rects=pages;
                borrowed=mat;
                node=owner.New(owner.set.transform,name);
                vertices=new Il2CppStructArray<Vector3>(4*count);
                normals=new Il2CppStructArray<Vector3>(4*count);
                uv=new Il2CppStructArray<Vector2>(4*count);
                int[] order=new int[6*count];
                for(int i=0;i<count;i++)
                {
                    int a=i*4,b=i*6;
                    order[b]=a;order[b+1]=a+1;order[b+2]=a+2;
                    order[b+3]=a;order[b+4]=a+2;order[b+5]=a+3;
                }
                mesh=new Mesh();
                mesh.name=name;
                mesh.hideFlags=HideFlags.HideAndDontSave;
                mesh.MarkDynamic();
                mesh.vertices=vertices;mesh.uv=uv;mesh.normals=normals;
                mesh.triangles=(Il2CppStructArray<int>)order;
                node.AddComponent<MeshFilter>().sharedMesh=mesh;
                var r=node.AddComponent<MeshRenderer>();
                r.sharedMaterial=mat;
                r.shadowCastingMode=ShadowCastingMode.Off;
                r.receiveShadows=false;
                r.renderingLayerMask=owner.renderingMask;
                r.allowOcclusionWhenDynamic=false;
            }
            catch{Dispose();throw;}
        }

        internal void Upload(WreckDust.Card[] cards,int count,Vector3 normal)
        {
            if(!node)return;
            if(count==0||!borrowed)
            {
                if(node.activeSelf)node.SetActive(false);
                return;
            }
            var x=vertices.AsSpan();
            var y=normals.AsSpan();
            var z=uv.AsSpan();
            int end=count*4;
            var pivot=cards[0].Centre;
            if(previous>end)x.Slice(end,previous-end).Clear();
            for(int i=0;i<count;i++)
            {
                ref readonly var c=ref cards[i];
                var r=rects[c.Tile];
                int k=i*4;
                var p=c.Centre-pivot;
                x[k]=V(p-c.Width-c.Height);x[k+1]=V(p+c.Width-c.Height);
                x[k+2]=V(p+c.Width+c.Height);x[k+3]=V(p-c.Width+c.Height);
                y[k]=y[k+1]=y[k+2]=y[k+3]=normal;
                z[k]=new Vector2(r.x,r.y);z[k+1]=new Vector2(r.z,r.y);
                z[k+2]=new Vector2(r.z,r.w);z[k+3]=new Vector2(r.x,r.w);
            }
            previous=end;
            node.transform.SetPositionAndRotation(V(pivot),Quaternion.identity);
            mesh.vertices=vertices;mesh.normals=normals;mesh.uv=uv;
            mesh.RecalculateBounds();
            if(!node.activeSelf)node.SetActive(true);
        }

        public void Dispose()
        {
            if(node){node.SetActive(false);U.Destroy(node);}
            if(mesh)U.Destroy(mesh);
        }
    }
}
