// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Only switches and cosmetic gate fragments are children of the renderer.
// Nothing in this file authorizes damage, changes fog, or writes to navigation.
using System;
using System.Threading.Tasks;
using UnityEngine;
using N=System.Numerics;
using Log=DoW4AIAMap.Plugin;
namespace NorthVandea;
internal sealed partial class Indicators {
    sealed class Leaf {
        internal GameObject Parts;
        internal readonly GameObject[] Actors=new GameObject[20];
        internal readonly GameObject[] Hot=new GameObject[16];
        internal readonly Material[] Skin=new Material[3];
        internal bool Awake;
        internal bool Flash;
    }
    readonly Leaf[] leaves={new(),new()};
    Task<Casting[]> read;
    Casting[] pieces;
    int initialized;
    bool failed;
    GameObject sectionRoot;
    static Quaternion Spin(N.Quaternion q)=>new(q.X,q.Y,q.Z,q.W);
    void EnableImpact(Material metal,Transform[] native) {
        // No Unity or scene access in the decoder. It owns its own read-only
        // resource and can finish independently if a scene closes mid-load.
        sectionRoot=Part(root.transform,"North Vandea • shutter response",null,null);
        sectionRoot.SetActive(false);
        var bulb=new LockPlate();
        bulb.Post(-N.Vector3.UnitZ,N.Vector3.UnitZ*.15f,.028f,1f,LockPlate.Cut.Inlay,5,false);
        bulb.Post(N.Vector3.UnitZ*.15f,N.Vector3.UnitZ,1f,.028f,LockPlate.Cut.Inlay,5,false);
        var fleck=Shape("Bright chips",bulb);
        var hot=Clone(metal,"Gate spall",new(1f,.44f,.097f),0,.1f,3.7f);
        for(int i=0;i<2;i++){
            var leaf=leaves[i];
            leaf.Parts=Part(sectionRoot.transform,"Armour "+i,null,null);
            leaf.Parts.SetActive(false);
            for(int m=0;m<3;m++){
                var t=m==0?native[i]:native[i].Find("AIA_UA_nv_local"+m+(i==0?"__wdoor":"__sdoor"));
                var draw=t?t.GetComponent<MeshRenderer>():null;
                if(!draw||!draw.sharedMaterial)throw new MissingMemberException("Vandea gate panels");
                leaf.Skin[m]=draw.sharedMaterial;
            }
            for(int n=0;n<leaf.Hot.Length;n++){
                var a=leaf.Hot[n]=Part(sectionRoot.transform,"Clinker "+n,fleck,hot,false);
                a.SetActive(false);
            }
        }
        sectionRoot.SetActive(true);
        read=Task.Run<Casting[]>(DecodeSafe);
    }
    static Casting[] DecodeSafe(){
        try{
            using var stream=typeof(SectionBook).Assembly.GetManifestResourceStream(SectionBook.Key);
            return SectionBook.Open(stream);
        }catch(Exception){return default;}
    }
    void DropImpact(Exception error){
        failed=true;pieces=null;read=null;
        if(sectionRoot)sectionRoot.SetActive(false);
        Log.L.LogWarning("North Vandea • panel breakup unavailable • "+error.Message);
    }
    void Warm(){
        if(pieces==null){
            if(read==null||!read.IsCompleted)return;
            pieces=read.GetAwaiter().GetResult();read=null;
            if(pieces==null)throw new InvalidOperationException("Gate section data");
        }
        if(initialized>=pieces.Length)return;
        var piece=pieces[initialized];
        var leaf=leaves[piece.Gate];
        var d=leaf.Actors[piece.Index];
        if(!d)d=leaf.Actors[piece.Index]=Part(leaf.Parts.transform,"Rib "+piece.Index,null,null);
        Part(d.transform,"Shutter casting",Shape("Broken gate "+initialized,piece.Plate),leaf.Skin[piece.Sheet]);
        initialized++;
        if(initialized==pieces.Length)Log.L.LogInfo("North Vandea • both destructible shutters drawn");
    }
    void Impacts(RidgeView v){
        if(failed)return;
        try{
            Warm();
            for(int k=0;k<leaves.Length;k++){
                var id=(GateId)k;
                var p=v.Handles.At(id).Skin;
                var leaf=leaves[k];
                float seconds=(v.Tick-p.LastHit)/(float)v.Hz;
                bool hit=p.LastHit>=0&&seconds>=0;
                bool flash=hit&&seconds<.52f;
                bool play=hit&&p.Breached&&seconds<Tear.Life&&initialized>=(k+1)*SectionBook.PerSet;
                if(!flash&&!play&&!leaf.Awake&&!leaf.Flash)continue;
                var eventAt=new Tear(id,p.Strike,p.Shift);
                if(leaf.Awake!=play){leaf.Awake=play;leaf.Parts.SetActive(play);}
                if(play)for(int j=0;j<SectionBook.Actors;j++){
                    var item=leaf.Actors[j];
                    var f=eventAt.Piece(pieces[k*SectionBook.PerSet+j],seconds);
                    if(f.Shown){
                        item.transform.localPosition=Unity(f.Centre);
                        item.transform.localRotation=Spin(f.Rotation);
                    }
                    if(item.activeSelf!=f.Shown)item.SetActive(f.Shown);
                }
                if(flash||leaf.Flash){
                    for(int j=0;j<leaf.Hot.Length;j++){
                        var item=leaf.Hot[j];
                        var fx=flash?eventAt.Flare(j,seconds,p.Breached):default;
                        if(fx.Shown){
                            item.transform.localPosition=Unity(fx.Centre);
                            item.transform.localRotation=Spin(fx.Rotation);
                            item.transform.localScale=Unity(fx.Scale);
                        }
                        if(item.activeSelf!=fx.Shown)item.SetActive(fx.Shown);
                    }
                    leaf.Flash=flash;
                }
            }
        }catch(Exception error){DropImpact(error);}
    }
}
