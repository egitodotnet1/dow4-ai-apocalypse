// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Visuals only. The terrain module still owns every moving door, its material,
// and the native world. No Unity colliders, polling for troops or light sources.
using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using KingArt.BattleLib;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Log=DoW4AIAMap.Plugin;
using U=UnityEngine.Object;
using V=System.Numerics.Vector3;
namespace NorthVandea;
internal sealed partial class Indicators : IDisposable {
    static readonly Guid Snow=new("63337442-61f7-4fd1-b98d-c688c65f9bab");
    static Indicators active;
    static RidgeBattle owner;
    static bool skip;
    static int retry;
    internal static void Close(){
        var prior=active;
        active=null;owner=null;skip=false;retry=0;
        prior?.Dispose();
    }
    static Transform Find(out Material palette,out uint mask,out Transform[] native){
        palette=null;mask=0;native=null;
        foreach(var a in AppDomain.CurrentDomain.GetAssemblies()){
            if(a.IsDynamic||a.GetName().Name!="DoW4AIATerrain"||a.ManifestModule.ModuleVersionId!=Snow)continue;
            Type t=a.GetType("DoW4AIATerrain.Work",true);
            var fld=t.GetField("doors",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.DeclaredOnly);
            if(fld?.FieldType!=typeof(Transform[]))throw new MissingFieldException("winter gates");
            var pair=(Transform[])fld.GetValue(null);
            if(pair==null||pair.Length!=2||!pair[0]||!pair[1]||!pair[0].parent||pair[0].parent!=pair[1].parent)return null;
            if(pair[0].name!="AIA_UA_nv_gate_w"||pair[1].name!="AIA_UA_nv_gate_s")return null;
            var draw=pair[0].GetComponent<MeshRenderer>();
            if(!draw||!draw.sharedMaterial)return null;
            palette=draw.sharedMaterial;mask=draw.renderingLayerMask;
            native=pair;
            return pair[0].parent;
        }
        return null;
    }
    internal static void Late(){
        try{
            var run=FieldService.Current;
            if(!ReferenceEquals(run,owner)){Close();owner=run;}
            var view=run?.View;
            if(skip||run==null)return;
            if(view==null||view.Status!=Shutters.Ready||!run.Matches(Battle.Instance)){
                if(active!=null)Close();
                return;
            }
            if(active==null){
                if(view.Tick<retry)return;
                retry=view.Tick+view.Hz*2;
                if(!FieldService.Authenticated())return;
                var parent=Find(out var mat,out uint mask,out var pair);
                if(!parent||!mat)return;
                var path=AppDomain.CurrentDomain.GetData("aia.atlas.folder."+Survey.Map) as string;
                if(string.IsNullOrWhiteSpace(path)||Path.GetFileName(path)!="NorthVandea")return;
                var ground=Hillside.Load(Path.Combine(path,"ua8_ground.bin"),Edition.Ground);
                active=new Indicators();
                active.Build(parent,mat,mask,ground);
                try{active.EnableImpact(mat,pair);}catch(Exception fault){active.DropImpact(fault);}
                Log.L.LogInfo("North Vandea • four switch stands ready");
            }
            if(!active.root){Close();return;}
            active.Draw(view);
        }catch(Exception ex){
            Close();owner=FieldService.Current;skip=true;
            Log.L.LogWarning("North Vandea • controls stay on HUD • "+ex.Message);
        }
    }
    readonly List<U> held=new();
    GameObject root;
    sealed class Post {
        internal Transform Arm;
        internal GameObject Zone;
        internal MeshRenderer Lamp;
        internal int Mode=-1;
        internal float Angle=-1;
        internal bool Visible;
    }
    readonly Post[] desks=new Post[4];
    readonly Material[] colors=new Material[4];
    int layer;
    uint mask;
    int seen=-1;
    static Vector3 Unity(V a)=>new(a.X,a.Y,a.Z);
    Mesh Shape(string title,LockPlate item){
        if(item.Vertices.Count>16000||item.Count==0||item.Count>6000)throw new InvalidDataException(title);
        var body=new Mesh();held.Add(body);
        body.name="North Vandea • "+title;
        int n=item.Vertices.Count;
        var v=new Vector3[n];var normal=new Vector3[n];var uv=new Vector2[n];
        for(int i=0;i<n;i++){
            var s=item.Vertices[i];v[i]=Unity(s.Point);normal[i]=Unity(s.Normal);
            uv[i]=new(s.UV.X,s.UV.Y);
        }
        body.vertices=(Il2CppStructArray<Vector3>)v;body.normals=(Il2CppStructArray<Vector3>)normal;
        body.uv=(Il2CppStructArray<Vector2>)uv;
        body.triangles=(Il2CppStructArray<int>)item.Triangles.ToArray();
        body.RecalculateBounds();body.RecalculateTangents();body.UploadMeshData(true);
        return body;
    }
    GameObject Part(Transform parent,string name,Mesh mesh,Material material,bool cast=true){
        var p=new GameObject(name);
        p.transform.SetParent(parent,false);p.layer=layer;
        if(!mesh)return p;
        p.AddComponent<MeshFilter>().sharedMesh=mesh;
        var draw=p.AddComponent<MeshRenderer>();
        draw.sharedMaterial=material;draw.renderingLayerMask=mask;draw.receiveShadows=cast;
        draw.shadowCastingMode=cast?ShadowCastingMode.On:ShadowCastingMode.Off;
        return p;
    }
    Material Clone(Material source,string name,Color tint,float metal,float gloss,float emission=0f){
        var m=new Material(source);held.Add(m);
        m.name="North Vandea / "+name;
        if(m.HasProperty("_BaseColor"))m.SetColor("_BaseColor",tint);
        if(m.HasProperty("_Smoothness"))m.SetFloat("_Smoothness",gloss);
        if(m.HasProperty("_Metallic"))m.SetFloat("_Metallic",metal);
        if(emission>0&&m.HasProperty("_EmissiveColor")){
            m.SetColor("_EmissiveColor",new(tint.r*emission,tint.g*emission,tint.b*emission,1));
            if(m.HasProperty("_EmissiveExposureWeight"))m.SetFloat("_EmissiveExposureWeight",0);
        }
        return m;
    }
    void Build(Transform parent,Material surface,uint bits,Hillside ground){
        layer=parent.gameObject.layer;mask=bits;
        root=Part(parent,"North Vandea • gate consoles",null,null);
        root.SetActive(false);
        var brass=Clone(surface,"Relay brass",new(1.04f,.703f,.351f),.49f,.38f);
        colors[0]=Clone(surface,"Sealed",new(1.0f,.21f,.087f),.08f,.38f,.65f);
        colors[1]=Clone(surface,"Turn",new(1.03f,.66f,.17f),.08f,.4f,.81f);
        colors[2]=Clone(surface,"Released",new(.17f,.91f,.69f),.08f,.42f,.73f);
        colors[3]=Clone(surface,"Discharged",new(.19f,.17f,.16f),.11f,.15f);
        var m=new Lockstand();
        var body=Shape("Iron control",m.Frame);
        var trim=Shape("Bezel",m.Trim);
        var bar=Shape("Lock",m.Handle);
        var lens=Shape("Signal",m.Lights);
        for(int j=0;j<4;j++){
            var post=new Lever((GateId)(j/2),j%2==0);
            var ax=new SignalAxes(post,ground);
            var site=Part(root.transform,"Gate control "+j,body,surface).transform;
            site.localPosition=Unity(ax.Foot);
            site.localRotation=Quaternion.LookRotation(Unity(ax.Forward),Vector3.up);
            Part(site,"Bezel",trim,brass);
            var p=desks[j]=new Post();
            p.Arm=Part(site,"Throw",bar,surface).transform;
            p.Arm.localPosition=Unity(SignalAxes.Pivot);
            p.Lamp=Part(site,"Lenses",lens,colors[0],false).GetComponent<MeshRenderer>();
            var ring=Shape("Attendance "+j,Lockstand.Halo(ax,ground));
            p.Zone=Part(root.transform,"Operator reach "+j,ring,colors[1],false);
            p.Zone.SetActive(false);
        }
        root.SetActive(true);
    }
    void Draw(RidgeView snapshot){
        if(seen==snapshot.Tick)return;
        int age=seen<0?0:snapshot.Tick-seen;
        seen=snapshot.Tick;
        Impacts(snapshot);
        for(int j=0;j<4;j++){
            int gate=j/2;
            var p=desks[j];var id=(GateId)gate;
            GatePose g=snapshot.Leaves.At(id);
            SignalBox hint=snapshot.Handles.At(id);
            bool local=snapshot.Local>0&&snapshot.Local<=4&&(snapshot.Local==Survey.Defender)==(j%2==0);
            bool destroyed=hint.Skin.Breached||g.Integrity==0;
            bool moving=g.Phase is not(GatePhase.Sealed or GatePhase.Open);
            // No cue for a concealed squad. Only show actual travel or the user's own operation.
            int light=destroyed?3:moving||local&&hint.Own>0?1:g.Phase==GatePhase.Open?2:0;
            bool zone=local&&!destroyed&&!moving&&(snapshot.Local==1||!g.Passable)&&
                (hint.Capacity>0||hint.Own>0||hint.Contact||FieldPanel.GateGuide);
            if(zone!=p.Visible){p.Zone.SetActive(zone);p.Visible=zone;}
            if(light!=p.Mode){p.Lamp.sharedMaterial=colors[light];p.Mode=light;}
            float turn=destroyed?.94f:(float)(-g.OffsetY/50.25);
            if(local&&hint.Own>0)turn+=.35f*(g.Passable?-1:1)*hint.Progress/100f;
            float angle=SignalAxes.Angle(turn);
            if(p.Angle>=0&&age>0&&age<snapshot.Hz)
                angle=Math.Clamp(angle,p.Angle-5f*age/snapshot.Hz,p.Angle+5f*age/snapshot.Hz);
            if(Math.Abs(p.Angle-angle)>.0001f){
                p.Arm.localRotation=Quaternion.AngleAxis(angle*Mathf.Rad2Deg,Vector3.right);
                p.Angle=angle;
            }
        }
    }
    public void Dispose(){
        if(root){root.SetActive(false);U.Destroy(root);}root=null;
        foreach(var a in held)if(a)U.Destroy(a);
        held.Clear();
    }
}
