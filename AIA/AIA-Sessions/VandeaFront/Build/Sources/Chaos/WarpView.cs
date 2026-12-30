// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Post-observer of paid stage lists. No hook on health, damage, balance or simulation.
using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Object=UnityEngine.Object;
namespace Demeisen.Chaos;
internal static partial class WarpView {
    static WarpBank bank;
    static FieldInfo stageList,card,at,when,enabled;
    static readonly StageRack rack=new();
    static readonly List<Part> live=new();
    static System.Numerics.Vector3 V(Vector3 p)=>new(p.x,p.y,p.z);
    static Vector3 U(System.Numerics.Vector3 p)=>new(p.X,p.Y,p.Z);
    static readonly Dictionary<Surface,Mesh> meshes=new();
    static readonly Dictionary<string,Texture2D> textures=new();
    static readonly Dictionary<string,AsyncOperationHandle<GameObject>> assets=new();
    static readonly HashSet<string> logged=new();
    static Shader shader;
    static float last;
    static IntPtr battle;
    sealed class Part {
        public GameObject Go;
        public Mesh Tile;
        public RuneGround Terrain;
        public Il2CppStructArray<Vector3> Verts;
        float lastFit=float.NegativeInfinity,oldScale,oldAngle;
        void Fit(float now,float scale,float angle){
            // Hold updates for sub-pixel changes after the terrain scan. Never
            // edit a cached mesh shared with another battle or another cast.
            if(!Tile||Terrain==null)return;
            if(Terrain.Ready&&now-lastFit<.060f&&Math.Abs(oldAngle-angle)<1.4f&&Math.Abs(oldScale-scale)<.16f)return;
            var buffer=Verts.AsSpan();float a=angle*Mathf.Deg2Rad;
            float cos=Mathf.Cos(a),sin=Mathf.Sin(a);
            for(int j=0;j<buffer.Length;j++){
                var v=buffer[j];
                var xz=RuneGround.World(v.x,v.z,scale,cos,sin);
                buffer[j]=new Vector3(v.x,Terrain.Delta(xz.X,xz.Y,now)+.095f,v.z);
            }
            Tile.SetVertices(Verts,0,buffer.Length);
            lastFit=now;oldScale=scale;oldAngle=angle;
        }
        public Material Mat;
        public Layer Layer;
        public Vector3 Floor;
        public Cue Cue;
        public float Born;
        public bool Update(float now){
            float t=now-Born;
            if(t>=Cue.End||!Go)return false;
            if(Mat){
                var f=Cue.Sample(Layer,t);
                var s=f.Scale;
                var tr=Go.transform;
                tr.localScale=new Vector3(s.X,Tile?1:s.Y,s.Z);
                if(Tile)Fit(now,s.X,f.Angle);
                float angle=f.Angle;
                if(Cue.Shape==Surface.Nimbus||Cue.FaceCamera){
                    angle=Cue.FaceCamera?f.Angle:0;
                    var cam=Camera.main;
                    if(cam){var forward=cam.transform.forward;angle+=Mathf.Atan2(forward.x,forward.z)*Mathf.Rad2Deg;}
                }
                tr.SetPositionAndRotation(Floor+new Vector3(0,f.Rise,0),Quaternion.Euler(0,angle,0)*(Cue.Shape==Surface.Nimbus?Quaternion.Euler(0,0,f.Angle):Quaternion.identity));
                // HDRP unlit colour map carries donor gradients. Keep the screen dark outside the sprite.
                var c=f.Tint;float alpha=Mathf.Clamp01(c.W);
                float gain=Layer.Blend==2?alpha*1.85f:1.3f;
                var color=new Color(c.X*gain,c.Y*gain,c.Z*gain,alpha);
                if(Mat.HasProperty("_UnlitColor"))Mat.SetColor("_UnlitColor",color);
                else {
                    Mat.SetColor("_BaseColor",color);
                    if(Mat.HasProperty("_EmissiveColor"))Mat.SetColor("_EmissiveColor",color*.72f);
                }
            }
            return true;
        }
        public void Release(){
            if(Go)Object.Destroy(Go);if(Mat)Object.Destroy(Mat);if(Tile)Object.Destroy(Tile);
            Go=null;Mat=null;Tile=null;Verts=null;Terrain=null;
        }
    }
    static FieldInfo Info(Type type,string name)=>AccessTools.Field(type,name)??throw new MissingFieldException(type.FullName,name);
    internal static void Attach(Harmony h){
        var type=AccessTools.TypeByName("DoW4UAPort.Barrage");
        var fx=AccessTools.TypeByName("DoW4UAPort.AbilityFx");
        if(type==null||fx==null)throw new MissingMemberException("Chaos stage provider");
        stageList=Info(type,"StageHits");var item=stageList.FieldType.GetGenericArguments()[0];
        card=Info(item,"Card");at=Info(item,"At");when=Info(item,"When");enabled=Info(fx,"Enabled");
        var run=AccessTools.Method(type,"RunStages");var land=AccessTools.Method(fx,"Land");
        if(run==null||land==null)throw new MissingMethodException("stage cues");
        bank=new WarpBank(Path.Combine(Plugin.Dir,"Chaos.vfx"));
        foreach(var id in new[]{Score.Chaos,Score.Daemon,Score.End,Score.Doom})foreach(var c in Score.Make(id))
            if(!(c.Shape==Surface.Native?bank.Keys.ContainsKey(c.Key):bank.Layers.ContainsKey(c.Key)))throw new InvalidDataException(c.Key);
        h.Patch(run,prefix:new HarmonyMethod(typeof(WarpView),nameof(Before)),postfix:new HarmonyMethod(typeof(WarpView),nameof(After)));
        h.Patch(land,prefix:new HarmonyMethod(typeof(WarpView),nameof(AllowOriginal)));
        try{RitesAttach(h,type);}catch(Exception e){Plugin.Warn("secondary cast observer",e);}
        try{Gates(h);}catch(Exception e){Plugin.Warn("portal layer unavailable",e);}
        Plugin.Logbook.LogInfo($"Chaos | stage observer ready, {bank.Layers.Count} source layers, {bank.Keys.Count} base effects");
    }
    static void Before(out int __state){
        __state=-1;
        try{if((bool)enabled.GetValue(null))__state=((IList)stageList.GetValue(null)).Count;}
        catch(Exception e){Plugin.Warn("capture spell list",e);}
    }
    static void After(int __state){
        if(__state<0)return;
        try{
            var list=(IList)stageList.GetValue(null);
            if(__state>=list.Count)return; // Refunds and failed targeting have no effects.
            var first=list[__state];string id=(string)card.GetValue(first);
            float impact=Score.FirstHit(id);if(impact==0)return;
            float start=Time.time,max=start,closest=float.PositiveInfinity;
            Vector3 origin=Vector3.zero;
            for(int i=__state;i<list.Count;i++){
                var hit=list[i];if((string)card.GetValue(hit)!=id)continue;
                float time=(float)when.GetValue(hit);
                if(time<closest){closest=time;origin=(Vector3)at.GetValue(hit);}
                max=Math.Max(max,time);
            }
            if(!float.IsFinite(closest)||Math.Abs(closest-start-impact)>.26f){
                Plugin.Logbook.LogWarning("Chaos | unexpected timing for "+id+", keeping pack visuals");return;
            }
            if(Begin(id,origin,start,max)&&id==Score.End){
                var film=rack.Items[rack.Items.Count-1];
                if(film.Minor||film.Card!=id)return;
                for(int i=__state;i<list.Count;i++){
                    var hit=list[i];if((string)card.GetValue(hit)!=id)continue;
                    var point=V((Vector3)at.GetValue(hit));
                    if(film.Near(point,.25f)||film.Pillars?.Count>=32)continue;
                    film.Pillars??=new();
                    film.Pillars.Add((point,(float)when.GetValue(hit)));
                }
            }
        }catch(Exception e){Plugin.Warn("effect handoff",e);}
    }
    static void World(){
        var instance=KingArt.BattleLib.Battle.Instance;
        var key=instance==null||instance._isMultiplayerGame?IntPtr.Zero:instance.Pointer;
        float now=Time.time;
        if(battle!=key||last>now+.5f){
            foreach(var p in live)p.Release();
            live.Clear();rack.Clear();rituals.Clear();seenSites.Clear();scanned.Clear();arrivals.Clear();battle=key;
        }
        last=now;
    }
    internal static bool Begin(string id,Vector3 at,float born,float final){
        World();
        if(bank==null||battle==IntPtr.Zero||live.Count>=StageRack.MaxLive-20||Score.Impact(id)==0)return false;
        if(!float.IsFinite(at.x)||!float.IsFinite(at.z))return false;
        var cues=Score.Make(id);
        foreach(var c in cues)if(c.Shape==Surface.Native)Preload(c.Key);
        if(!ShaderReady()||!rack.Admit(new Film(id,V(at),born,cues,false,final)))return false;
        Plugin.Logbook.LogInfo($"Chaos | {id} pending at ({at.x:F1}, {at.z:F1}) first +{Score.FirstHit(id):F2}s primary +{Score.Impact(id):F2}s");
        return true;
    }
    static bool AllowOriginal(string __0,Vector3 __1,float __2){
        try{
            if(bank==null||__0==null||!(bool)enabled.GetValue(null))return true;
            if(Score.Impact(__0)>0){
                if(rack.Items.Count==0&&rack.Remaining==0)return true;
                World();
                int n=rack.Refreshed;
                bool handled=rack.Landing(__0,V(__1),Time.time,__2);
                if(rack.Refreshed!=n&&logged.Add("echo "+__0))
                    Plugin.Logbook.LogInfo("Chaos | "+__0+" local late strike active");
                return !handled;
            }
            if(Rites.Resolve(__0).form!=Rites.Display.None)Accent(__0,__1,__2);
        }catch(Exception e){Plugin.Warn("pack landing",e);}
        return true;
    }
    static void Preload(string alias){
        if(bank==null||assets.ContainsKey(alias))return;
        try{
            string key=bank.Keys[alias];
            assets.Add(alias,Addressables.LoadAssetAsync<GameObject>(new Il2CppSystem.Object(IL2CPP.ManagedStringToIl2Cpp(key))));
        }catch(Exception e){Plugin.Warn("catalog "+alias,e);}
    }
    static Vector3 Ground(Vector3 p){
        var heights=new SpellGround(p.y);
        var top=new Vector3(p.x,p.y+68f,p.z);
        foreach(var hit in Physics.RaycastAll(top,Vector3.down,124f)){
            if(hit.normal.y<.18f||!hit.collider||hit.collider.isTrigger)continue;
            heights.Consider(hit.point.y);
        }
        p.y=heights.Result;
        return p;
    }
    static Mesh Shape(Surface type){
        if(meshes.TryGetValue(type,out var mesh)&&mesh)return mesh;
        var s=new Shell(type);var p=new Vector3[s.V.Length];var uv=new Vector2[p.Length];
        for(int j=0;j<p.Length;j++){
            var a=s.V[j];var b=s.UV[j];p[j]=new Vector3(a.X,a.Y,a.Z);uv[j]=new Vector2(b.X,b.Y);
        }
        mesh=new Mesh{name="Chaos "+type,hideFlags=HideFlags.HideAndDontSave};
        mesh.vertices=p;mesh.uv=uv;mesh.triangles=s.Idx;
        mesh.RecalculateNormals();mesh.RecalculateTangents();mesh.RecalculateBounds();
        meshes[type]=mesh;
        return mesh;
    }
    static Texture2D SurfaceMap(Layer l){
        if(textures.TryGetValue(l.Key,out var t)&&t)return t;
        t=new Texture2D(l.Width,l.Height,TextureFormat.RGBA32,true,false);
        try{
            t.name="Chaos "+l.Key;t.hideFlags=HideFlags.HideAndDontSave;
            t.wrapMode=TextureWrapMode.Clamp;t.filterMode=FilterMode.Trilinear;
            t.LoadRawTextureData(l.Upload(t.mipmapCount));
            t.Apply(true,true);textures[l.Key]=t;return t;
        }catch{Object.Destroy(t);throw;}
    }
    static Material MaterialFor(Layer l,bool wrap){
        return SurfaceMaterial(SurfaceMap(l),l.Key,l.Blend==2,wrap);
    }
    static Material SurfaceMaterial(Texture2D sheet,string key,bool add,bool wrap){
        var m=new Material(shader);
        try{
            m.name="Chaos "+key;
            bool direct=m.HasProperty("_UnlitColorMap");
            if(!direct&&!m.HasProperty("_BaseColorMap"))throw new InvalidOperationException("HDRP surface");
            string prop=direct?"_UnlitColorMap":"_BaseColorMap";
            m.SetTexture(prop,sheet);
            if(direct)m.EnableKeyword("_UNLIT_COLOR_MAP");
            if(!direct&&m.HasProperty("_EmissiveColorMap")){
                m.EnableKeyword("_EMISSIVE_COLOR_MAP");m.SetTexture("_EmissiveColorMap",sheet);
            }
            void Set(string key,float value){if(m.HasProperty(key))m.SetFloat(key,value);}

            Set("_EmissiveExposureWeight",0);
            Set("_SurfaceType",1);Set("_BlendMode",add?1:0);
            Set("_SrcBlend",1);Set("_DstBlend",add?1:10);
            Set("_AlphaSrcBlend",1);Set("_AlphaDstBlend",10);Set("_ZWrite",0);
            Set("_TransparentZWrite",0);Set("_CullMode",0);Set("_CullModeForward",0);
            Set("_DoubleSidedEnable",1);Set("_AlphaCutoffEnable",0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");m.EnableKeyword("_DOUBLESIDED_ON");
            m.renderQueue=add?3006:3002;
            if(wrap)sheet.wrapMode=TextureWrapMode.Repeat;
            return m;
        }catch{Object.Destroy(m);throw;}
    }
    static void Spawn(Film film,Cue c,float now){
        var p=new Part{Born=film.Born,Cue=c};
        try{
            p.Floor=Ground(U(film.Origin)+new Vector3(c.X,0,c.Z));
            if(c.Shape==Surface.Native){
                if(!assets.TryGetValue(c.Key,out var op)||!op.IsDone||op.Status!=AsyncOperationStatus.Succeeded||!op.Result){
                    if(logged.Add("miss"+c.Key))Plugin.Logbook.LogWarning("Chaos | unavailable effect "+c.Key);return;
                }
                var prefab=op.Result;
                p.Go=Object.Instantiate(prefab,p.Floor,Quaternion.identity);
                if(!p.Go)return;
                foreach(var collider in p.Go.GetComponentsInChildren<Collider>(true))if(collider)collider.enabled=false;
                p.Go.transform.localScale=p.Go.transform.localScale*c.Size;
                foreach(var system in p.Go.GetComponentsInChildren<ParticleSystem>(true))if(system)system.Play(false);
            }else{
                if(!shader)return;
                p.Layer=bank.Layers[c.Key];
                p.Mat=MaterialFor(p.Layer,c.Shape==Surface.Skirt);
                p.Go=new GameObject("Chaos "+c.Key);
                Mesh surface=Shape(c.Shape);
                if(!film.Minor&&c.X==0&&c.Z==0&&(c.Shape==Surface.Floor||c.Shape==Surface.Locator)){
                    if(film.Terrain==null){
                        var center=p.Floor;
                        film.Terrain=new RuneGround(center.y,(x,z)=>Ground(center+new Vector3(x,0,z)).y,now);
                    }
                    p.Terrain=film.Terrain;
                    p.Tile=Object.Instantiate(surface);
                    p.Tile.name="Chaos | "+c.Key+" on ground";
                    p.Tile.hideFlags=HideFlags.HideAndDontSave;
                    p.Tile.MarkDynamic();p.Verts=p.Tile.vertices;
                    surface=p.Tile;
                }
                p.Go.AddComponent<MeshFilter>().sharedMesh=surface;
                var r=p.Go.AddComponent<MeshRenderer>();
                r.receiveShadows=false;r.shadowCastingMode=ShadowCastingMode.Off;
                r.sharedMaterial=p.Mat;
            }
            Object.Destroy(p.Go,Mathf.Max(.01f,c.End+film.Born-now+.1f));
            if(p.Update(now)){
                live.Add(p);film.Spawned++;
                if(logged.Add(c.Key))Plugin.Logbook.LogInfo($"Chaos | FX {c.Key} {c.Shape} origin=({p.Floor.x:F1}, {p.Floor.y:F1}, {p.Floor.z:F1}) t={now-film.Born:F2}");
            }else p.Release();
        }catch(Exception e){p.Release();Plugin.Warn("layer "+c.Key,e);}
    }
    internal static void Tick(){
        if(bank==null)return;
        if(gates.Count!=0)Pulse();
        if(rack.Items.Count+live.Count+rack.Remaining==0)return;
        World();float now=Time.time;
        foreach(var film in rack.Items){
            var grid=film.Terrain;
            if(grid==null||grid.Ready)continue;
            try{
                grid.Fill(14,now);
                if(grid.Ready)Plugin.Logbook.LogInfo($"Chaos | {film.Card} ground fitted with {grid.Queries} shared samples, offsets {grid.Low:F3} to {grid.High:F3} m");
            }catch(Exception e){film.Terrain=null;Plugin.Warn("ground fitting",e);}
        }
        for(int j=live.Count-1;j>=0;j--){
            var p=live[j];bool keep=false;
            try{keep=p.Update(now);}catch(Exception e){Plugin.Warn("layer playback",e);}
            if(!keep){p.Release();live.RemoveAt(j);}
        }
        rack.Play(now,live.Count,Spawn,Finish);
    }
    static void Finish(Film f){
        if(!f.Minor||logged.Add("accent "+f.Card))
            Plugin.Logbook.LogInfo("Chaos | "+f.Card+" played "+f.Spawned+" of "+f.Plan.Length+" layers");
    }
}
