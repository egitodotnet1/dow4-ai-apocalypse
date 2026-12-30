// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Match the existing private Guard structure art by scale, mesh and mount.
// Move the visible child only. No creation, orders, aim, animation or visibility.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using KingArt.BattleLib;
using UnityEngine;
using Log=DoW4AIAMap.Plugin;

namespace NorthVandea;
internal static class BatteryFit {
    const string BaseKey="DoW4.ModKit.Visuals.StructureVisuals";
    static readonly Guid Kit=new("f0edf2f0-e23d-4b5c-b683-352094d8873d");
    static readonly Vector3 Foot=new(-.8677f,-8.566879f,-.4166f);
    static RidgeBattle last;
    static Chart chart;
    static bool unavailable;
    static float delay;
    internal static void End(){
        var old=chart;chart=null;last=null;unavailable=false;delay=0;
        if(old!=null)old.Return();
    }
    internal static void Late(){
        try{
            var run=FieldService.Current;
            if(!ReferenceEquals(last,run)){End();last=run;}
            if(run==null||unavailable)return;
            if(run.View==null||!run.Matches(Battle.Instance)||!FieldService.Authenticated()){End();return;}
            delay-=Math.Clamp(Time.unscaledDeltaTime,0,.20f);
            if(delay>0)return;
            int permit=Magazine.Footing();
            delay=permit==0?.5f:.12f;
            if(permit!=0)chart??=Chart.Open();
            chart?.Fit(permit);
        }catch(Exception e){
            End();unavailable=true;
            Log.L.LogWarning("North Vandea • standard structure anchors • "+e.GetBaseException().Message);
        }
    }
    internal sealed class Chart {
        sealed class Mount {
            internal Transform Parent,Child;
            internal Vector3 Origin,Used;
            internal bool Keep,Foreign;
            internal void Reset(){
                if(Child!=null&&Parent!=null&&Child.parent==Parent&&
                   (Child.localPosition-Used).sqrMagnitude<.000001f)Child.localPosition=Origin;
            }
        }
        readonly IDictionary records;
        readonly FieldInfo child,root,rule,id;
        readonly Mount[] guns=new Mount[Survey.Count];
        internal Chart(IDictionary data,Type body,Type paint){
            records=data??throw new ArgumentNullException(nameof(data));
            FieldInfo Contract(Type t,string name,Type value){
                var x=t.GetField(name,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance);
                return x?.FieldType==value?x:throw new MissingFieldException(t.Name,name);
            }
            child=Contract(body,"Child",typeof(GameObject));
            root=Contract(body,"Root",typeof(Transform));
            rule=Contract(body,"Rule",paint);
            id=Contract(paint,"Structure",typeof(string));
        }
        internal static Chart Open(){
            foreach(var a in AppDomain.CurrentDomain.GetAssemblies()){
                if(a.IsDynamic||a.GetName().Name!="DoW4.ModKit"||a.ManifestModule.ModuleVersionId!=Kit)continue;
                var kind=a.GetType(BaseKey,true);
                var target=a.GetType(BaseKey+"+Attached",true);
                var paint=a.GetType(BaseKey+"+Rule",true);
                var field=kind.GetField("Live",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
                if(field==null||field.FieldType!=typeof(Dictionary<,>).MakeGenericType(typeof(IntPtr),target))
                    throw new MissingFieldException("Structure visual registry");
                return new Chart(field.GetValue(null) as IDictionary,target,paint);
            }
            throw new MissingMemberException("Guard kit unavailable");
        }
        static bool Shape(Transform t,GameObject go){
            var filter=go.GetComponent<MeshFilter>();
            var mesh=filter==null?null:filter.sharedMesh;
            var render=go.GetComponent<MeshRenderer>();
            if(render==null||!render.enabled||mesh==null||mesh.vertexCount!=3300||mesh.subMeshCount!=2)return false;
            var span=t.lossyScale;
            if(!((span-new Vector3(.6f,.6f,.6f)).sqrMagnitude<.000004f&&t.up.y>.999995f))return false;
            var low=mesh.bounds.min;var high=mesh.bounds.max;
            return Math.Abs(low.y-Foot.y)<.02f&&Math.Abs(high.y-10.49546f)<.02f&&
                   Math.Abs(low.x+16.10577f)<.02f&&Math.Abs(high.z-18.69862f)<.02f;
        }
        void Candidate(object row,int enabled){
            if(row==null)return;
            var key=rule.GetValue(row);
            if(key==null||id.GetValue(key)as string!=Survey.Structure)return;
            var visual=child.GetValue(row) as GameObject;
            var parent=root.GetValue(row) as Transform;
            if(parent==null||visual==null||!visual.activeInHierarchy)return;
            var t=visual.transform;
            if(t==null||t.parent!=parent)return;
            var place=parent.position;
            for(int j=0;j<guns.Length;j++){
                if((enabled&(1<<j))==0||!Survey.Matches(j+1,place.x,-place.z))continue;
                var prior=guns[j];
                if(prior!=null&&prior.Keep)return;
                if(!Shape(t,visual))return;
                var p=Survey.Seat(j+1);
                if(!(Math.Abs(place.y-p.Height)<.45))return;
                var target=new Vector3((float)p.X,(float)p.Height,-(float)p.Z);
                var d=target-t.TransformPoint(Foot);
                if(!(Math.Abs(d.y)<6&&d.x*d.x+d.z*d.z<1.21f))return;
                if(prior!=null&&prior.Child==t&&prior.Parent==parent){
                    // A fresh update by another component is never fought.
                    prior.Keep=true;
                    if(prior.Foreign)return;
                    if((prior.Used-t.localPosition).sqrMagnitude>.000001f&&
                       (prior.Origin-t.localPosition).sqrMagnitude>.000001f){prior.Foreign=true;return;}
                }else{
                    prior?.Reset();
                    guns[j]=prior=new(){Child=t,Parent=parent,Origin=t.localPosition,Used=t.localPosition};
                }
                prior.Keep=true;
                if(d.sqrMagnitude<.000001f)return;
                t.position=t.position+d;
                prior.Used=t.localPosition;
                if(!((target-t.TransformPoint(Foot)).sqrMagnitude<.000004f)){
                    prior.Reset();guns[j]=null;
                    throw new InvalidOperationException("Gun bed mismatch");
                }
                return;
            }
        }
        internal void Fit(int enabled){
            foreach(var ring in guns)if(ring!=null)ring.Keep=false;
            if(enabled!=0)foreach(DictionaryEntry row in records)Candidate(row.Value,enabled);
            for(int i=0;i<guns.Length;i++)if(guns[i] is {Keep:false} r){r.Reset();guns[i]=null;}
        }
        internal void Return(){
            for(int j=0;j<guns.Length;j++){
                try{guns[j]?.Reset();}catch(Exception e){Log.L.LogWarning("North Vandea • mount removed "+e.Message);}
                guns[j]=null;
            }
        }
    }
}
