// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// The terrain remains in the map assembly. Borrow a managed read-only level
// function for the active battle and keep the original player output untouched.
using System;
using UnityEngine;
using Battle=KingArt.BattleLib.Battle;
using N2=System.Numerics.Vector2;
namespace Demeisen.Chaos;
internal sealed class LegionLens {
    const string Ticket="aia.north-vandea.legion.support.v1";
    static Func<N2,float> current;
    readonly Pose[] terrain;
    readonly LegionSole feet;
    readonly Footing stance;
    readonly string owner,first;
    readonly float range;
    bool silent;
    internal LegionLens(Recipe d){
        feet=LegionSole.Get(d);
        stance=Footing.Match(d);
        owner=d.Key;
        first=d.Key+".base";
        terrain=new Pose[d.Bones];
        range=stance!=null?384:d.Bones<=23?282:196;
    }
    internal static void Begin(bool camera){
        current=null;
        if(!camera)return;
        try{
            if(AppDomain.CurrentDomain.GetData(Ticket)is not Tuple<IntPtr,Func<N2,float>> link)return;
            var live=Battle.Instance;
            if(live!=null&&live.Pointer!=IntPtr.Zero&&live.Pointer==link.Item1&&!live._isMultiplayerGame)
                current=link.Item2;
        }catch(Exception e){Plugin.Warn("winter surface",e);}
    }
    internal Pose[] Place(Pose[] rest,int[] parents,SkinnedMeshRenderer skin,Transform anchor,
                            Vector3 position,Vector3 scale,float squared,string item){
        if(current==null||silent||(feet==null&&stance==null)||!(squared<range*range)||!skin||
           rest.Length!=terrain.Length||!anchor)return rest;
        try{
            if(!skin.isVisible||!skin.enabled||skin.forceRenderingOff||!anchor.gameObject.activeInHierarchy||
               !(anchor.up.y>.99998f&&Math.Abs(scale.x-scale.y)+Math.Abs(scale.y-scale.z)<.008f))return rest;
            var fw=anchor.forward;
            var floor=new Slope(current,new N2(position.x,-position.z),new N2(fw.x,-fw.z),scale.y,position.y);
            if(!floor.Ready)return rest;
            if(stance!=null){
                bool fitted=owner=="lw_fulgrim"?stance.Contour(floor,rest,parents,terrain):stance.Fit(floor,rest,parents,terrain);
                if(!fitted)return rest;
            }
            else if(!feet.Match(floor,rest,parents,terrain,owner,item??first,out _,out _))return rest;
            float x=Math.Clamp((range-MathF.Sqrt(squared))/(range*.28f),0,1);
            float y=Math.Clamp(3.2f-31*MathF.Abs(floor.Zero-position.y)/scale.y,0,1);
            float f=Math.Min(x,y);
            if(f<1){
                float amount=f*f*(3-2*f);
                for(int i=0;i<rest.Length;i++)terrain[i]=Pose.Mix(rest[i],terrain[i],amount);
            }
            return terrain;
        }catch(Exception e){
            silent=true;
            Plugin.Warn("winter feet "+owner,e);
            return rest;
        }
    }
}
