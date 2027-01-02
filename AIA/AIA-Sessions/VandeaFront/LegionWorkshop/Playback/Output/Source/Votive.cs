// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using UnityEngine;
using N=System.Numerics.Vector3;
namespace Demeisen.Chaos;

internal sealed partial class Carrier {
    TwinCut twin;
    bool OwnEdge()=>present&&Member>=0&&Active!=null&&Alive&&Visible&&Skin.isVisible&&Arsenal.Sighted(this);
    internal void SubmitEdge(Player actual,bool continuous,float squared,float scale){
        if(rite!=null){SubmitRite(actual,continuous,squared,scale);return;}
        if(twin==null)return;
        if(!(squared<225f*225f)||!OwnEdge()){twin.Clear();return;}
        if(!twin.Begin(Time.time,actual.StrokeAge,actual.Weight,scale,continuous))return;
        var joint=body[twin.Hand];
        if(!joint){twin.Clear();return;}
        var m=joint.localToWorldMatrix;
        var points=twin.Markers;
        var world=twin.World;
        for(int i=0;i<points.Length;i++){
            var v=points[i];
            var p=m.MultiplyPoint3x4(new Vector3(v.X,v.Y,v.Z));
            world[i]=new N(p.x,p.y,p.z);
        }
        twin.Commit();
    }
    void DrawCut(Lines g,float time){
        if(twin.Hand==0)return;
        if(OwnEdge())twin.Draw(g,time);
        else twin.Clear();
    }
}
