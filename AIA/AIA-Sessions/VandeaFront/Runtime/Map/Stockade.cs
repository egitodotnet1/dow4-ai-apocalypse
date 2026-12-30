// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// One alternative site on a normal helper proposal. Never issue construction here.
using System;
using System.Reflection;
using HarmonyLib;
using KingArt.BattleLib;
using KingArt.BattleLib.Construction;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Navigation;
using KingArt.BattleLib.Resources;
using Vectrics;
using Vec=UnityEngine.Vector3;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Ids=Il2CppSystem.Collections.Generic.List<int>;
namespace NorthVandea;

internal sealed record Station(int Side,string Room,string Need,string Menu,float R,float P,float Width,
    GroundMark Pad,GroundMark Clear){
    internal float Margin2(GroundMark other){
        float x=Clear.X-Pad.X,z=Clear.Z-Pad.Z;
        float dot=x*(other.X-Pad.X)+z*(other.Z-Pad.Z);
        float k=Math.Clamp(dot/(x*x+z*z),0f,1f);
        return other.Distance2(new(Pad.X+x*k,Pad.Z+z*k));
    }
}

internal static partial class FieldService {
    static FieldInfo pendingPos,pendingId,pendingAt;
    static bool YardFields(Type type){
        const BindingFlags mask=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        pendingPos=type.GetField("PendingPos",mask);
        pendingId=type.GetField("PendingId",mask);
        pendingAt=type.GetField("PendingAt",mask);
        return pendingPos?.FieldType==typeof(Vec)&&!pendingPos.IsInitOnly&&
               pendingId?.FieldType==typeof(string)&&pendingAt?.FieldType==typeof(float);
    }
    static void Arms(Battle __0,Slot __2,ConstructionOptionId __3,ref Vec __4){
        var run=Current;
        if(run==null||!run.Matches(__0))return;
        try{
            if(run.Bot(__0,(int)__2))run.TryCourt(__0,__2,__3,ref __4);
        }catch(Exception e){run.Warn("factory placement",e);}
    }
    static void SiteReceipt(Battle __0,object __1,float __2){
        var run=Current;
        if(run==null||__1==null||!run.HasReceipt||!run.Matches(__0))return;
        try{
            // PackAI counts structures after four seconds and retries a refused site.
            // Its bookkeeping must refer to the position the actual order used.
            int side=(int)controllingSlot.GetValue(__1);
            if(!run.Bot(__0,side)||!float.IsFinite(__2)||(float)pendingAt.GetValue(__1)!=__2)return;
            var point=(Vec)pendingPos.GetValue(__1);
            if(run.ConfirmCourt(__0,side,(string)pendingId.GetValue(__1),point,out var applied))
                pendingPos.SetValue(__1,applied);
        }catch(Exception e){run.Warn("factory receipt",e);}
    }
}

internal sealed partial class RidgeBattle {
    readonly Ids buildingsHere=new();
    int attemptedCourts;
    Station pendingCourt;
    Vec priorCourt;
    int appliedTick;
    internal bool HasReceipt=>pendingCourt!=null;
    internal bool ConfirmCourt(Battle b,int side,string name,Vec proposed,out Vec issued){
        issued=default;
        var c=pendingCourt;
        if(c==null||c.Side!=side)return false;
        pendingCourt=null;
        if(b.CurrentTick!=appliedTick||c.Room!=name||(priorCourt-proposed).sqrMagnitude>.0001f)return false;
        issued=new Vec(c.Pad.X,proposed.y,c.Pad.Z);
        return true;
    }
    bool Empty(Battle b,Slot sl,Station target){
        // Inspect only own structures. No search for enemy units or locations.
        var s=b._structureSystem;
        buildingsHere.Clear();s.GetBattleSlotStructuresEntityIds(sl,buildingsHere);
        if(buildingsHere.Count>1024)return false;
        bool own=false,ready=false;
        float radius=target.Width+16;
        var home=NorthernArmy.Home[target.Side-1];
        for(int i=0;i<buildingsHere.Count;i++){
            int e=buildingsHere[i];
            if(e<=0||!s.IsStructure(e,out var k)||s.GetEntityId(k)!=e||s.GetBattleSlotId(k)!=sl)return false;
            var q=s.GetStructurePosition(k);var mark=new GroundMark(q.X,q.Y);
            var id=s.GetIdentifier(k);
            if(!mark.Good||id==target.Room||target.Margin2(mark)<radius*radius)return false;
            if(id=="bdg_cha_hq_s1"&&mark.Distance2(home)<=25&&s.IsConstructionFinished(k))own=true;
            if(id==target.Need&&s.IsConstructionFinished(k))ready=true;
        }
        return own&&ready;
    }
    static bool FlatCourt(Battle b,Station offer){
        var nav=b._navigationSystem;
        if(nav==null)return false;
        var pad=offer.Pad;
        float lo=float.PositiveInfinity,hi=float.NegativeInfinity;
        // Same 14 m full foundation used in the atlas. Include both the
        // twelve-sample outer and the eight-sample placement rings.
        for(int ring=0;ring<4;ring++){
            int n=ring==0?1:ring==2?12:8;
            int r=ring==0?0:ring==1?7:14;
            for(int j=0;j<n;j++){
                float a=j*(2*MathF.PI/n);
                var p=new Vector2D{X=pad.X+MathF.Cos(a)*r,Y=pad.Z+MathF.Sin(a)*r};
                if(!nav.IsLegalPosition(p,NavMeshType.Ground))return false;
                float y=Assets.Code.BattleUtil.BattlefieldUtilExtension.GetFloorHeight(p);
                if(!float.IsFinite(y))return false;
                lo=Math.Min(lo,y);hi=Math.Max(hi,y);
                if(hi-lo>1.5f)return false;
            }
        }
        // Revalidate the proposed exit corridor against the active ground.
        float tx=(offer.Clear.X-pad.X)/124f,tz=(offer.Clear.Z-pad.Z)/124f;
        for(int i=0;i<=8;i++){
            float t=i*.125f*124f;
            for(int j=-1;j<=1;j++){
                float s=j*offer.Width;
                var p=new Vector2D{X=pad.X+tx*t+tz*s,Y=pad.Z+tz*t-tx*s};
                if(!nav.IsLegalPosition(p,NavMeshType.Ground))return false;
            }
        }
        return true;
    }
    internal void TryCourt(Battle b,Slot sl,ConstructionOptionId id,ref Vec pos){
        var options=b._constructionSystem;
        var wallet=b._resourceSystem;
        if(id==ConstructionOptionId.Invalid||options==null||wallet==null||b._structureSystem==null||
            !options.TryGetConstructionOption(sl,id,out var item)||item==null||item.ModelId!=id||item.Hidden||
            item.Status!=ConstructionOptionModel.ConstructionOptionStatus.Visible||item.BuildCost==null||
            item.BuildCost.Length<1||item.BuildCost.Length>8)return;
        int side=(int)sl;
        if(!float.IsFinite(pos.x+pos.y+pos.z)||pos.y!=0||side<1||side>4||
           NorthernArmy.Home[side-1].Distance2(new(pos.x,pos.z))>148*148)return;
        for(int k=2*(side-1);k<2*side;k++){
            var offer=Stockades.Docks[k];
            int bit=1<<k;
            if((attemptedCourts&bit)!=0||offer.Side!=side||offer.Room!=item.StructureIdentifier||
               offer.Menu!=item.Identifier||!offer.Pad.Good||!offer.Clear.Good||
               !options.TryGetConstructionOptionId(offer.Menu,sl,out var source)||source!=id)continue;
            float r=0,p=0;
            for(int j=0;j<item.BuildCost.Length;j++){
                var cost=item.BuildCost[j];
                if(!float.IsFinite(cost.Amount)||cost.Amount<0)return;
                if(cost.TypeOfResource==ResourceType.Requisition)r+=cost.Amount;
                else if(cost.TypeOfResource==ResourceType.Power)p+=cost.Amount;
                else if(cost.Amount!=0)return;
            }
            if(r!=offer.R||p!=offer.P||!(wallet.GetResource(sl,ResourceType.Requisition)>=r)||
               !(wallet.GetResource(sl,ResourceType.Power)>=p)||!Empty(b,sl,offer)||!FlatCourt(b,offer))return;
            // One try per facility. On any native rejection the helper gets
            // all its ordinary ground choices from the next attempt onwards.
            priorCourt=pos;appliedTick=b.CurrentTick;
            pendingCourt=offer;attemptedCourts|=bit;
            pos=new Vec(offer.Pad.X,pos.y,offer.Pad.Z);
            return;
        }
    }
}
