// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using KingArt.BattleLib;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Log=DoW4AIAMap.Plugin;
using Obj=UnityEngine.Object;

namespace NorthVandea;

// One optional replacement for the skinned body of the one authenticated
// Foundry build. No material, rig, shader, visibility, aim or shadow override.
// Original bindposes and live Advance are carried through both transitions.
internal static class SnowOptics {
    internal static readonly Guid Module=new("157463bd-5342-4a49-a909-3fa744e04471");
    static RidgeBattle observed;
    static Company optics;
    static bool inactive;
    internal static void End(){
        var old=optics;optics=null;observed=null;inactive=false;
        old?.Dispose();
    }
    internal static void Late(){
        try{
            var live=FieldService.Current;
            if(!ReferenceEquals(live,observed)){End();observed=live;}
            if(live==null||inactive||live.View==null)return;
            if(!live.Matches(Battle.Instance)){End();return;}
            if(optics==null)optics=Company.Discover();
            optics.Show(Math.Clamp(Time.unscaledDeltaTime,0,.16f));
        }catch(Exception e){
            var old=optics;optics=null;inactive=true;
            old?.Dispose();
            Log.L.LogWarning("North Vandea retains original Hektor • "+e.GetBaseException().Message);
        }
    }

    internal sealed class Company:IDisposable {
        readonly IDictionary hosts;
        readonly FieldInfo bank,skin,label,source;
        readonly string path;
        readonly List<Actor> actors=new(4);
        int review;
        float next;
        Task<OpticsPacket> job;
        OpticsPacket data;
        Mesh body,model;
        int part,phase,offset;
        bool complete;
        const BindingFlags Local=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
        const BindingFlags Global=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static;
        static FieldInfo Field(Type t,string name,Type expected){
            var info=t.GetField(name,Local);
            return info?.FieldType==expected?info:throw new MissingFieldException(t.Name,name);
        }
        internal Company(IDictionary collection,Type engine,Type ledger,string file){
            hosts=collection??throw new MissingMemberException("active engines");
            bank=Field(engine,"bank",ledger);
            skin=Field(engine,"sk",typeof(SkinnedMeshRenderer));
            label=Field(ledger,"label",typeof(string));
            source=Field(ledger,"cached",typeof(Mesh));
            path=file;
        }
        internal static Company Discover(){
            if(!OpticsPacket.Fits())throw new InvalidDataException("value layout");
            var where=AppDomain.CurrentDomain.GetData("aia.atlas.folder."+Survey.Map)as string;
            if(string.IsNullOrWhiteSpace(where)||Path.GetFileName(where)!="NorthVandea")
                throw new DirectoryNotFoundException("winter field");
            string file=Path.Combine(where,"Detail","Hektor.bin");
            if(!File.Exists(file))throw new FileNotFoundException("optional lens");
            foreach(var a in AppDomain.CurrentDomain.GetAssemblies()){
                if(a.IsDynamic||a.GetName().Name!="AIA.TitanFoundry"||a.ManifestModule.ModuleVersionId!=Module)continue;
                var stage=a.GetType("AIA.Foundry.Stage",true);
                var engine=a.GetType("AIA.Foundry.Engine",true);
                var ledger=a.GetType("AIA.Foundry.Bank",true);
                var active=stage.GetField("active",Global);
                if(active==null||active.FieldType!=typeof(Dictionary<,>).MakeGenericType(typeof(IntPtr),engine))
                    throw new MissingFieldException("active engine table");
                return new Company(active.GetValue(null)as IDictionary,engine,ledger,file);
            }
            throw new NotSupportedException("Foundry version");
        }
        static bool Allowed(Mesh m){
            if(!m||m.vertexCount!=OpticsPacket.Source||m.blendShapeCount!=1||
               m.GetBlendShapeName(0)!="Advance"||m.GetBlendShapeFrameCount(0)!=1||
               m.GetBlendShapeFrameWeight(0,0)!=100f)return false;
            int slots=m.subMeshCount;
            if(slots!=2&&slots!=OpticsPacket.Parts)return false;
            int solid=0;
            for(int i=0;i<OpticsPacket.Parts-1;i++)solid+=ConvoySheet.Original[i];
            for(int i=0;i<slots;i++){
                int n=slots==2?(i==0?solid:ConvoySheet.Original[^1]):ConvoySheet.Original[i];
                if(m.GetTopology(i)!=MeshTopology.Triangles||m.GetIndexCount(i)!=3*n)return false;
            }
            return m.bindposes?.Length==OpticsPacket.Joints;
        }
        void SurveyActors(){
            review++;
            // Read a small, existing provider table once every half second. No scene scan.
            foreach(object host in hosts.Values){
                if(host==null)continue;
                var ledger=bank.GetValue(host);
                if(ledger==null||!string.Equals(label.GetValue(ledger) as string,"movario",StringComparison.Ordinal))continue;
                var sk=skin.GetValue(host)as SkinnedMeshRenderer;
                if(!sk)continue;
                var asset=source.GetValue(ledger)as Mesh;
                if(!asset)continue;
                if(!body){
                    if(!Allowed(asset))throw new InvalidDataException("unrecognized body");
                    body=asset;
                }
                if(body!=asset||!(sk.sharedMesh==body||(complete&&model&&sk.sharedMesh==model)))continue;
                Actor existing=null;
                foreach(var a in actors)if(a.Is(sk)){existing=a;break;}
                if(existing==null&&sk.sharedMesh==body&&actors.Count<8){
                    existing=new Actor(sk,body);
                    actors.Add(existing);
                }
                if(existing!=null)existing.Seen=review;
            }
            for(int j=actors.Count-1;j>=0;j--){
                if(actors[j].Seen==review)continue;
                actors[j].Leave(model);actors.RemoveAt(j);
            }
        }
        // One managed upload or material page per presentation tick. The old
        // body remains installed until all attributes and both skin endpoints fit.
        bool Prepare(){
            if(complete)return true;
            if(data==null){
                if(job==null){job=Task.Run(()=>OpticsPacket.Open(path));return false;}
                if(!job.IsCompleted)return false;
                data=job.GetAwaiter().GetResult();job=null;
            }
            if(!body)throw new InvalidDataException("retired skin");
            switch(phase++){
            case 0:
                model=new Mesh{name="North Vandea / Hektor / distance",indexFormat=IndexFormat.UInt32};
                model.vertices=(Il2CppStructArray<Vector3>)data.Vert;data.Vert=null;
                break;
            case 1:model.normals=(Il2CppStructArray<Vector3>)data.Normal;data.Normal=null;break;
            case 2:model.tangents=(Il2CppStructArray<Vector4>)data.Tangent;data.Tangent=null;break;
            case 3:model.uv=(Il2CppStructArray<Vector2>)data.UV;data.UV=null;break;
            case 4:model.boneWeights=(Il2CppStructArray<BoneWeight>)data.Weight;data.Weight=null;break;
            case 5:model.bindposes=body.bindposes;model.subMeshCount=body.subMeshCount;break;
            case 6:
                int count=model.subMeshCount==2?
                    (part==0?OpticsPacket.Elements-OpticsPacket.Last:OpticsPacket.Last):ConvoySheet.Counts[part]*3;
                int[] page=data.Face[offset..(offset+count)];
                model.SetTriangles((Il2CppStructArray<int>)page,part,false,0);
                if(model.GetIndexCount(part)!=count)throw new InvalidDataException("missing triangle page");
                offset+=count;part++;
                if(part<model.subMeshCount)phase--;
                else data.Face=null;
                break;
            case 7:
                model.AddBlendShapeFrame("Advance",100f,(Il2CppStructArray<Vector3>)data.Shift,
                                  (Il2CppStructArray<Vector3>)data.Turn,null);
                data.Shift=null;data.Turn=null;
                break;
            case 8:
                if(model.vertexCount!=OpticsPacket.Vertices||model.blendShapeCount!=1||
                   model.bindposes.Length!=OpticsPacket.Joints||offset!=OpticsPacket.Elements)
                    throw new InvalidDataException("incomplete model");
                model.bounds=body.bounds;
                model.UploadMeshData(true);
                data=null;complete=true;
                Log.L.LogInfo("North Vandea • Hektor distance skin ready at "+model.vertexCount+" vertices");
                break;
            }
            return complete;
        }
        internal void Show(float dt){
            if((next-=dt)<=0){next=.5f;SurveyActors();}
            if(actors.Count==0||!Prepare())return;
            var camera=Camera.main;
            foreach(var a in actors)a.Draw(camera,model,dt);
        }
        internal int Count=>actors.Count;
        internal bool Complete=>complete;
        public void Dispose(){
            bool inUse=false;
            foreach(var a in actors){
                try{a.Leave(model);if(a.StillUses(model))inUse=true;}
                catch(Exception){inUse=true;}
            }
            actors.Clear();
            if(!inUse&&model)Obj.Destroy(model);
            if(job!=null)_=job.ContinueWith(t=>{_ = t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
            model=null;body=null;data=null;job=null;
        }
    }

    internal sealed class Actor {
        internal int Seen;
        readonly SkinnedMeshRenderer target;
        readonly Mesh source;
        OpticalRange range;
        bool owned;
        internal Actor(SkinnedMeshRenderer target,Mesh source){
            this.target=target;this.source=source;
        }
        internal bool Is(SkinnedMeshRenderer other)=>target==other;
        internal bool StillUses(Mesh candidate)=>target&&candidate&&target.sharedMesh==candidate;
        internal static float Pixels(Camera lens,Transform t){
            if(!lens||!lens.isActiveAndEnabled||!t)return 0;
            // Orthographic cameras share this policy but have no distance divisor.
            float z=lens.WorldToScreenPoint(t.TransformPoint(new Vector3(0f,48f,0f))).z;
            float scale=Mathf.Abs(t.lossyScale.y);
            if(!(scale>.0001f)||!(z>scale*60f+lens.nearClipPlane))return 0;
            float h=48f*scale*lens.pixelHeight*Math.Abs(lens.projectionMatrix.m11);
            return lens.orthographic?h:h/z;
        }
        void Change(Mesh current,Mesh next){
            if(!target||!current||!next||target.sharedMesh!=current)return;
            var box=target.localBounds;
            float phase=target.GetBlendShapeWeight(0);
            if(!float.IsFinite(phase))throw new InvalidDataException("invalid stride");
            try{
                target.sharedMesh=next;
                target.localBounds=box;
                target.SetBlendShapeWeight(0,phase);
                if(target.sharedMesh!=next||MathF.Abs(target.GetBlendShapeWeight(0)-phase)>.001f)
                    throw new InvalidDataException("stride readback");
                owned=next!=source;
            }catch{
                if(target&&(target.sharedMesh==next||target.sharedMesh==current)){
                    target.sharedMesh=current;target.localBounds=box;target.SetBlendShapeWeight(0,phase);
                }
                throw;
            }
        }
        internal void Draw(Camera lens,Mesh model,float dt){
            if(!target||!source||!model)return;
            Mesh now=target.sharedMesh;
            if(now==source)owned=false;
            if(now!=source&&(!owned||now!=model))return;
            if(!target.enabled||target.forceRenderingOff||!target.gameObject.activeInHierarchy){
                range=default;return;
            }
            bool next=range.Select(Pixels(lens,target.transform),dt);
            if(next!=owned)Change(now,next?model:source);
        }
        internal void Leave(Mesh model){
            if(owned)Change(model,source);
            range=default;owned=false;
        }
    }
}
