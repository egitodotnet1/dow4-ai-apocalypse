using System;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using U=UnityEngine.Object;
using static Princeps.Sunreach.Metric;

namespace Princeps.Ground;

// Build one piece per setup step. Only the current hull tier draws, and
// only during the measured event. No double-sided projection through armour.
internal sealed class BoreSurface:IDisposable
{
    readonly Mesh[] meshes=new Mesh[6];
    readonly MeshRenderer[] display=new MeshRenderer[6];
    readonly int layer;
    readonly Transform root,air;
    Task<BoreData> job;
    Task<Princeps.Transit.RailProjection> profile;
    internal Princeps.Transit.RailExposure Bank {get;private set;}
    BoreTint wash,ports;
    int next,active=-1,source;
    float strength;
    bool disposed;
    internal int Uploads {get;private set;}
    internal int Frames {get;private set;}
    internal int VisibleTier=>active;

    internal BoreSurface(int worldLayer)
    {
        layer=worldLayer;
        root=Item(null,"Recoil illumination");
        root.gameObject.layer=layer;
        root.gameObject.SetActive(false);
        job=Task.Run(BoreData.Load);
        air=Item(null,"Free rail discharge");
        air.gameObject.layer=layer;
        profile=Task.Run(()=>Princeps.Transit.OpticalWarmup.Prepare(Princeps.Sunreach.KitFile.Open));
    }

    internal bool Stage()
    {
        if(disposed||job==null)return true;
        if(wash==null){wash=new BoreTint(true);return false;}
        if(ports==null){ports=new BoreTint(false);return false;}
        if(Bank==null)
        {
            if(!profile.IsCompleted)return false;
            Bank=new Princeps.Transit.RailExposure(air,layer,1,profile.GetAwaiter().GetResult(),false);
            profile=null;
            return false;
        }
        if(!job.IsCompleted)return false;
        var data=job.GetAwaiter().GetResult();
        Bake(data.Sets[next],next);
        data.Sets[next]=null;
        if(++next<meshes.Length)return false;
        job=null;
        Record.Event("sleeve","ready maps=2 tiers=3 ports=20 linear=half");
        return true;
    }

    void Bake(BoreData.Face part,int ix)
    {
        bool panel=(ix&1)!=0;
        var mesh=meshes[ix]=new Mesh();
        mesh.name=(panel?"Bore windows L":"Bore casing L")+(ix/2);
        mesh.hideFlags=HideFlags.HideAndDontSave;
        int n=part.Points.Length;
        if(n>65000)mesh.indexFormat=IndexFormat.UInt32;
        var v=new Il2CppStructArray<Vector3>(n);
        var a=new Il2CppStructArray<Vector3>(n);
        var u=new Il2CppStructArray<Vector2>(n);
        var points=v.AsSpan();
        var normals=a.AsSpan();
        var uv=u.AsSpan();
        for(int j=0;j<n;j++)
        {
            ref readonly var p=ref part.Points[j];
            points[j]=Point(p.Position);
            normals[j]=Point(p.Normal);
            uv[j]=new Vector2(p.Sample.X,p.Sample.Y);
        }
        mesh.vertices=v;mesh.normals=a;mesh.uv=u;
        mesh.triangles=(Il2CppStructArray<int>)part.Triangles;
        mesh.RecalculateBounds();
        if(mesh.vertexCount!=n||mesh.GetIndexCount(0)!=part.Triangles.Length)
            throw new InvalidOperationException("Incomplete railgun surface");
        mesh.UploadMeshData(true);
        var node=Item(root,mesh.name).gameObject;
        node.layer=layer;
        node.AddComponent<MeshFilter>().sharedMesh=mesh;
        var view=display[ix]=node.AddComponent<MeshRenderer>();
        view.enabled=false;
        view.sharedMaterial=(panel?ports:wash).Surface;
        view.renderingLayerMask=1;
        view.allowOcclusionWhenDynamic=false;
        view.shadowCastingMode=ShadowCastingMode.Off;
        view.receiveShadows=false;
    }

    internal void Mount(Transform socket)
    {
        if(!socket||job!=null||next!=6)throw new InvalidOperationException("Missing sleeve");
        root.SetParent(socket,false);
        root.gameObject.SetActive(true);
    }

    internal void Show(int tier,int frame,float gain,ReadOnlySpan<byte> conductor,ReadOnlySpan<byte> metal)
    {
        if(disposed)return;
        if(tier is <0 or >2||frame<=0||!(gain>0)){Clear();return;}
        if(frame!=source||strength!=gain)
        {
            wash.Show(metal,gain);
            ports.Show(conductor,gain);
            source=frame;
            strength=gain;
            Uploads++;
        }
        if(active!=tier)
        {
            Set(false);
            active=tier;
            Set(true);
        }
        Frames++;
    }

    void Set(bool live)
    {
        if(active<0)return;
        int i=2*active;
        display[i].enabled=live;display[i+1].enabled=live;
    }

    internal void Clear()
    {
        Set(false);
        source=0;
        strength=0;
        active=-1;
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        Record.Event("sleeve",$"frames={Frames} uploads={Uploads} pieces={next}");
        if(root)U.Destroy(root.gameObject);
        foreach(var mesh in meshes)if(mesh)U.Destroy(mesh);
        wash?.Dispose();
        ports?.Dispose();
        try{Bank?.Dispose();}
        finally{if(air)U.Destroy(air);Bank=null;profile=null;job=null;}
    }
}
