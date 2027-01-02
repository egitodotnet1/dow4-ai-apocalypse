// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using UnityEngine;
using N=System.Numerics.Vector3;
namespace Demeisen.Chaos;

internal sealed partial class Carrier {
    StaffRite rite;
    static N StaffPoint(in Matrix4x4 m,N p){
        var v=m.MultiplyPoint3x4(new Vector3(p.X,p.Y,p.Z));
        return new N(v.x,v.y,v.z);
    }
    void SubmitRite(Player player,bool continuous,float squared,float scale){
        if(!continuous||!(squared<225f*225f)||!OwnEdge()||player.CastAge<0
              ||!body[StaffRite.Rod]||!body[StaffRite.Palm]){rite.Clear();return;}
        var m=body[StaffRite.Rod].localToWorldMatrix;
        var n=body[StaffRite.Palm].localToWorldMatrix;
        rite.Set(Time.time,player.CastAge,player.Weight,Mathf.Abs(scale),true,
             StaffPoint(m,StaffRite.Heel),StaffPoint(m,StaffRite.Mount),
             StaffPoint(m,StaffRite.Point),StaffPoint(n,StaffRite.Claw));
    }
    void DrawRite(Lines g,float time){
        if(OwnEdge())rite.Draw(g,time);
        else rite.Clear();
    }
}
