using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using U=UnityEngine.Object;
using N=System.Numerics;

namespace Princeps.Transit;

// One passive, reusable set per hull. No ownership over the tracked vehicle,
// ordnance renderer, donor material or their lifetimes. Dispose before those.
public sealed partial class ArmourLoss : IDisposable
{
    readonly Breakup show;
    readonly WreckDust cloud=new();
    readonly Transform[] sources=new Transform[Breakup.Count];
    readonly Transform[] targets=new Transform[Breakup.Capacity];
    readonly MeshRenderer[] pieces=new MeshRenderer[Breakup.Capacity];
    readonly MaterialPropertyBlock burn,steel;
    readonly ScrapPose[] previous=new ScrapPose[Breakup.Capacity];
    readonly GameObject set;
    readonly int layer;
    readonly uint renderingMask;
    Batch flash,dust;
    bool closed;
    int shade=-1;

    public long LifeKey=>show.Key;
    public N.Vector3 Origin=>show.Origin;
    public bool Active=>show.Active;
    public float Age=>show.Age;
    public int Meshes {get;private set;}
    public bool HasPlates=>show.Fractured;
    public int PlateCount=>show.Total-Breakup.Count;
    public bool HasPlumes=>flash!=null&&dust!=null;
    public int Cards=>HasPlumes&&Active?cloud.Lights+cloud.Plumes:0;

    static N.Vector3 N3(Vector3 v)=>new(v.x,v.y,v.z);
    static N.Quaternion Q4(Quaternion q)=>new(q.x,q.y,q.z,q.w);
    static Vector3 V(N.Vector3 v)=>new(v.X,v.Y,v.Z);
    static Quaternion Q(N.Quaternion q)=>new(q.X,q.Y,q.Z,q.W);

    GameObject New(Transform under,string name)
    {
        var a=new GameObject(name);
        a.hideFlags=HideFlags.HideAndDontSave;
        a.layer=layer;
        a.transform.SetParent(under,false);
        a.SetActive(false);
        return a;
    }

    public ArmourLoss(Transform passiveTankRoot,Transform independentParent,Transform strikeParent,
                      bool ork,int layer,uint renderingMask,Func<string,Stream> open,Func<float,float,float> terrain)
    {
        if(!passiveTankRoot||!independentParent||layer is <0 or >31||
           independentParent==passiveTankRoot||independentParent.IsChildOf(passiveTankRoot))
            throw new ArgumentException("Expected a passive tank and an independent effect root");
        this.layer=layer;
        this.renderingMask=renderingMask;
        show=new Breakup(ork,terrain);
        try
        {
            set=New(independentParent,ork?"Disabled Kill Bursta":"Disabled Baneblade");
            burn=new MaterialPropertyBlock();
            steel=new MaterialPropertyBlock();
            var hull=passiveTankRoot.Find(ork?"AIA KillBursta.kit":"AIA Baneblade.kit");
            if(!hull)throw new InvalidOperationException("Missing rendered armour");
            for(int j=0;j<hull.childCount;j++)
            {
                var link=hull.GetChild(j);
                const string label="AIA joint ";
                if(!link.name.StartsWith(label,StringComparison.Ordinal)||
                    !int.TryParse(link.name.Substring(label.Length),out int id)||
                    id<0||id>=sources.Length||sources[id])
                    throw new InvalidOperationException("Unexpected armour joint");
                var donor=link.GetComponent<MeshRenderer>();
                var mesh=link.GetComponent<MeshFilter>().sharedMesh;
                var box=mesh.bounds;
                show.Last[id]=new LastPiece(true,default,default,N3(box.center),N3(box.extents));
                sources[id]=link;
                ++Meshes;
                if(id==0||id==13)continue;
                var item=New(set.transform,"Detached "+id);
                targets[id]=item.transform;
                item.AddComponent<MeshFilter>().sharedMesh=mesh;
                var r=pieces[id]=item.AddComponent<MeshRenderer>();
                r.sharedMaterials=donor.sharedMaterials;
                r.shadowCastingMode=ShadowCastingMode.Off;
                r.receiveShadows=true;
                r.renderingLayerMask=renderingMask;
                r.allowOcclusionWhenDynamic=false;
            }
            if(Meshes!=(ork?12:10)||!sources[0])throw new InvalidDataException("Hull parts");
            TryPlates(open);
            TryBatches(strikeParent,open);
        }
        catch{Dispose();throw;}
    }

    public bool Launch(long lifeKey,N.Vector3 hit,N.Vector3 travelDirection,N.Vector3 hullVelocity,bool observed)
    {
        if(closed)return false;
        if(!observed){Clear();show.Launch(lifeKey,hit,travelDirection,hullVelocity,false);return false;}
        if(show.HasLast&&LifeKey==lifeKey)return false;
        Clear();
        // Inactive but still owned roots retain the final displayed world poses.
        for(int i=0;i<sources.Length;i++)
        {
            ref var joint=ref show.Last[i];
            if(!joint.Present)continue;
            var node=sources[i];
            if(!node)return false;
            joint=joint with {Root=N3(node.position),Angle=Q4(node.rotation)};
        }
        return show.Launch(lifeKey,hit,travelDirection,hullVelocity,true);
    }

    void Burn()
    {
        int step=Age<.55f?(int)(Age*60):33+Math.Clamp((int)((Age-.55f)*10),0,24);
        if(step==shade)return;
        shade=step;
        float h=MathF.Exp(-Age*12.5f);
        float warm=MathF.Exp(-Age*3.8f);
        float coal=MathF.Exp(-Age*1.32f);
        burn.SetVector("_BaseColor",new Vector4(.096f+.39f*warm,.082f+.263f*warm,.071f+.144f*warm,1));
        burn.SetVector("_EmissiveColor",new Vector4(4.8f*h+.31f*warm+.014f,
            1.34f*h+.049f*warm+.009f,.27f*h+.012f*warm+.008f,1));
        steel.SetVector("_BaseColor",new Vector4(.069f+.23f*warm,.056f+.146f*warm,.044f+.086f*warm,1));
        steel.SetVector("_EmissiveColor",new Vector4(28*h+5.2f*warm+.94f*coal,
            9*h+.75f*warm+.032f*coal,1.62f*h+.052f*warm+.007f*coal,1));
        for(int i=0;i<show.Total;i++)
        {
            var item=pieces[i];
            if(!item||!show.Draw[i])continue;
            item.SetPropertyBlock(burn);
            if(i>=Breakup.Count)item.SetPropertyBlock(steel,interior[i]);
        }
    }

    public void Tick(float simulatedSeconds,N.Vector3 eye,N.Quaternion gaze,bool stillVisible)
    {
        if(closed||!Active)return;
        try
        {
            if(!set||!show.Tick(simulatedSeconds,eye,gaze,stillVisible)){Clear();return;}
            Burn();
            for(int i=0;i<show.Total;i++)
            {
                var node=targets[i];
                if(!node)continue;
                if(!show.Draw[i])
                {
                    if(node.gameObject.activeSelf)node.gameObject.SetActive(false);
                    continue;
                }
                var p=show.Shown[i];
                if(previous[i]!=p)
                {
                    node.SetPositionAndRotation(V(p.Root),Q(p.Angle));
                    previous[i]=p;
                }
                if(!node.gameObject.activeSelf)node.gameObject.SetActive(true);
            }
            if(!set.activeSelf)set.SetActive(true);
            if(HasPlumes)
            {
                cloud.Draw(show,eye,gaze);
                var normal=V(-N.Vector3.Transform(N.Vector3.UnitZ,gaze));
                flash.Upload(cloud.Hot,cloud.Lights,normal);
                dust.Upload(cloud.Cold,cloud.Plumes,normal);
            }
        }
        catch{Clear();throw;}
    }

    public void Clear()
    {
        show.Clear();
        if(set&&set.activeSelf)set.SetActive(false);
        shade=-1;
    }

    public void Dispose()
    {
        if(closed)return;
        closed=true;
        Clear();
        flash?.Dispose();
        dust?.Dispose();
        flash=null;dust=null;
        ReleasePlates();
        if(set)U.Destroy(set);
    }
}
