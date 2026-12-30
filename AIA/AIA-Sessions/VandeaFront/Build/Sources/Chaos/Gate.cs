// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
namespace Demeisen.Chaos;
internal static partial class WarpView {
    sealed class Gate {
        public GameObject Group;
        public MeshRenderer Owner;
        public Material[] Materials;
        public Transform[] Parts;
        public bool Shown;
        public void Release(){
            if(Group)Object.Destroy(Group);
            if(Materials!=null)foreach(var m in Materials)if(m)Object.Destroy(m);
        }
    }
    static readonly List<Gate> gates=new();
    static void Gates(Harmony h){
        var type=AccessTools.TypeByName("DoW4UAPort.RiftSpin");
        if(type==null)throw new MissingMemberException("rift interface");
        h.Patch(AccessTools.Method(type,"TryFind"),prefix:new HarmonyMethod(typeof(WarpView),nameof(FindGate)));
    }
    static bool FindGate(Transform __0,string __1,ref bool __result){
        if(!Well.Owns(__1)||bank==null)return true;
        // The stock swirl is one spinning model. Our replacement has stationary stairs.
        // Own just these two IDs, even if a material is unavailable.
        __result=true;
        if(!__0)return false;
        try{
            foreach(var child in __0.GetComponentsInChildren<Transform>(true)){
                if(!child)continue;
                string label=child.name;
                if(!label.StartsWith("ModKit",StringComparison.Ordinal)||!label.Contains(__1,StringComparison.Ordinal))continue;
                var master=child.GetComponent<MeshRenderer>();
                if(!master)continue;
                foreach(var gate in gates)if(gate.Owner==master)return false;
                if(!ShaderReady())return false;
                AttachLens(master);
                return false;
            }
            // Ask the helper to retry while ModKit finishes attaching the replacement.
            __result=false;
        }catch(Exception e){Plugin.Warn("rift attachment "+__1,e);}
        return false;
    }
    static bool ShaderReady(){
        if(!shader||!shader.isSupported)shader=Shader.Find("HDRP/Unlit");
        if(!shader||!shader.isSupported)shader=Shader.Find("HDRP/Lit");
        return shader&&shader.isSupported;
    }
    static void AttachLens(MeshRenderer master){
        int n=Well.Parts.Length;
        var g=new Gate{Owner=master,Materials=new Material[n],Parts=new Transform[n]};
        try{
            g.Group=new GameObject("AIA ritual aperture");
            g.Group.SetActive(false);
            g.Group.transform.SetParent(master.transform,false);
            g.Group.layer=master.gameObject.layer;
            for(int i=0;i<n;i++){
                var p=Well.Parts[i];
                var piece=new GameObject("CF "+p.key);
                piece.layer=g.Group.layer;
                g.Parts[i]=piece.transform;piece.transform.SetParent(g.Group.transform,false);
                piece.AddComponent<MeshFilter>().sharedMesh=Shape(p.surface);
                var renderer=piece.AddComponent<MeshRenderer>();
                renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
                renderer.sharedMaterial=g.Materials[i]=MaterialFor(bank.Layers[p.key],false);
            }
            gates.Add(g);
            if(logged.Add("lens"))Plugin.Logbook.LogInfo("Chaos | stationary basin, active warp aperture");
        }catch{g.Release();throw;}
    }
    static void Pulse(){
        float t=Time.time%360f;
        for(int j=gates.Count-1;j>=0;j--){
            var g=gates[j];
            try{
                if(!g.Group||!g.Owner){gates.RemoveAt(j);g.Release();continue;}
                bool active=g.Owner.enabled&&g.Owner.gameObject.activeInHierarchy&&!g.Owner.forceRenderingOff&&g.Owner.isVisible;
                if(active!=g.Shown){g.Shown=active;g.Group.SetActive(active);}
                if(!active)continue;
                for(int i=0;i<g.Parts.Length;i++){
                    var f=Well.Sample(i,t);var m=g.Materials[i];var s=f.Scale;var p=g.Parts[i];
                    p.localScale=new Vector3(s.X,s.Y,s.Z);
                    p.SetLocalPositionAndRotation(new Vector3(0,f.Rise,0),Quaternion.Euler(0,f.Angle,0));
                    var c=f.Tint;float power=c.W*1.85f;
                    var color=new Color(c.X*power,c.Y*power,c.Z*power,c.W);
                    if(m.HasProperty("_UnlitColor"))m.SetColor("_UnlitColor",color);
                    else {
                        m.SetColor("_BaseColor",color);
                        if(m.HasProperty("_EmissiveColor"))m.SetColor("_EmissiveColor",color*.72f);
                    }
                }
            }catch(Exception e){gates.RemoveAt(j);g.Release();Plugin.Warn("rift surface",e);}
        }
    }
}
