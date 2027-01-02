// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Display-only contact for the supplied animation modules on one authenticated local winter map.
using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using KingArt.BattleLib;
using Puppet=Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet;
using Log=DoW4AIAMap.Plugin;
using N2=System.Numerics.Vector2;
using N3=System.Numerics.Vector3;

namespace NorthVandea;
internal static class Ascent {
    const BindingFlags Instance=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.DeclaredOnly;
    static readonly Guid Iron=new("157463bd-5342-4a49-a909-3fa744e04471");
    static readonly Guid Red=new("c23707f2-3cee-43dc-9681-2a7e7018f15d");
    static readonly Harmony after=new("aia.northvandea.stride");
    static bool armed,quiet,busy;
    static int contact;
    static RidgeBattle last;
    static Hillside field;
    const string SurfaceKey="aia.north-vandea.legion.support.v1";
    static void GroundSignal(Tuple<IntPtr,Func<N2,float>> link){
        try{AppDomain.CurrentDomain.SetData(SurfaceKey,link);}
        catch(Exception e){Log.L.LogWarning("Winter support unavailable • "+e.Message);}
    }
    static FieldInfo label;
    internal static void End(){
        if(field!=null)GroundSignal(null);
        field=null;last=null;quiet=false;contact=0;
    }
    internal static void Close(){
        End();
        if(!armed)return;
        try{after.UnpatchSelf();armed=false;label=null;}
        catch(Exception e){Log.L.LogWarning("Winter tread close • "+e.Message);}
    }
    static void Sleep(Exception e){
        if(field!=null)GroundSignal(null);
        field=null;
        if(quiet)return;
        quiet=true;
        Log.L.LogWarning("Winter walk uses original flat cycle • "+e.GetBaseException().Message);
    }
    static void Shape(Type t,string name,Type type){
        if(t.GetField(name,Instance)?.FieldType!=type)throw new MissingFieldException(t.Name,name);
    }
    static MethodInfo Accept(Type t,bool tall){
        var args=tall?new[]{typeof(float)}:new[]{typeof(float),typeof(float)};
        var m=t.GetMethod("Tick",Instance,null,args,null);
        if(m==null||m.IsStatic||m.ReturnType!=typeof(void))throw new MissingMethodException(t.FullName,"Tick");
        Shape(t,"puppet",typeof(Puppet));
        Shape(t,"old",typeof(MeshRenderer));
        Shape(t,tall?"sk":"skin",typeof(SkinnedMeshRenderer));
        Shape(t,tall?"owner":"Owner",typeof(int));
        Shape(t,tall?"joints":"bones",typeof(Transform[]));
        Shape(t,tall?"t":"Hull",typeof(Transform));
        if(tall){
            Type sheet=t.Assembly.GetType("AIA.Foundry.Bank",true);
            Shape(t,"bank",sheet);Shape(sheet,"label",typeof(string));label=sheet.GetField("label",Instance);
        }
        return m;
    }
    static void Mount(){
        if(armed)return;
        foreach(var m in AppDomain.CurrentDomain.GetAssemblies()){
            if(m.IsDynamic)continue;
            string title=m.GetName().Name;
            bool tall=title=="AIA.TitanFoundry";
            if(!tall&&title!="DoW4TitanWalk")continue;
            if(m.ManifestModule.ModuleVersionId!=(tall?Iron:Red))continue;
            Type t=m.GetType(tall?"AIA.Foundry.Engine":"DoW4TitanWalk.Work+Body",true);
            after.Patch(Accept(t,tall),postfix:new HarmonyMethod(typeof(Ascent),
                tall?nameof(Walker):nameof(Brass)){priority=Priority.Last});
            armed=true;
        }
        if(!armed)throw new NotSupportedException("No matching rig");
    }
    internal static void Late(){
        try{
            var run=FieldService.Current;
            if(!ReferenceEquals(last,run)){End();last=run;}
            if(quiet||run?.View==null||field!=null)return;
            if(!run.Matches(Battle.Instance)||!FieldService.Authenticated())return;
            string where=AppDomain.CurrentDomain.GetData("aia.atlas.folder."+Survey.Map)as string;
            if(string.IsNullOrWhiteSpace(where)||Path.GetFileName(where)!="NorthVandea")return;
            var map=Hillside.Load(Path.Combine(where,"ua8_ground.bin"),Edition.Ground);
            Mount();
            field=map;
            if(run.Matches(Battle.Instance)&&run.View!=null)
                GroundSignal(Tuple.Create((IntPtr)run.View.Battle,(Func<N2,float>)map.Level));
        }catch(Exception e){Sleep(e);}
    }
    static void Walker(float __0,int ___owner,object ___bank,Puppet ___puppet,Transform ___t,
                    MeshRenderer ___old,SkinnedMeshRenderer ___sk,Transform[] ___joints){
        if(field==null||busy||!(__0>0))return;
        try{
            if(label==null||___bank==null||label.GetValue(___bank)as string!="movario")return;
            Step(true,___owner,___puppet,___t,___old,___sk,___joints);
        }catch(Exception e){Sleep(e);}
    }
    static void Brass(float __0,int ___Owner,Puppet ___puppet,Transform ___Hull,
                    MeshRenderer ___old,SkinnedMeshRenderer ___skin,Transform[] ___bones){
        if(field==null||busy||!(__0>0))return;
        try{Step(false,___Owner,___puppet,___Hull,___old,___skin,___bones);}
        catch(Exception e){Sleep(e);}
    }
    static bool Permit(){
        var active=last;
        return active?.View!=null&&ReferenceEquals(FieldService.Current,active)&&active.Matches(Battle.Instance);
    }
    static N3 Read(Vector3 v)=>new(v.x,v.y,v.z);
    static void Put(Transform dst,ShoePose pose){
        var a=pose.Offset;var q=pose.Rotation;
        dst.SetLocalPositionAndRotation(new Vector3(a.X,a.Y,a.Z),new Quaternion(q.X,q.Y,q.Z,q.W));
    }
    static void Step(bool tall,int actor,Puppet source,Transform hull,MeshRenderer old,
             SkinnedMeshRenderer skin,Transform[] joints){
        if(field==null||!Permit()||source==null||source.UnitEntityId!=actor||!source.IsVisible||
           !old||!old.enabled||!skin||!skin.enabled||skin.forceRenderingOff||!hull||!hull.gameObject.activeInHierarchy||
           joints==null||joints.Length!=(tall?41:213))return;
        var root=skin.rootBone;
        if(!root||root.parent!=hull||root!=skin.transform)return;
        float slide=tall?skin.GetBlendShapeWeight(0)*.01f:0;
        var size=root.lossyScale;
        float scale=tall?1f:1.62f;
        if(!(MathF.Abs(size.x-scale)+MathF.Abs(size.y-scale)+MathF.Abs(size.z-scale)<.018f&&
               root.up.y>.99998f&&slide>=0&&slide<=1.001f))return;
        var pos=root.position;var fw=root.forward;
        if(!(MathF.Max(MathF.Abs(pos.x),MathF.Abs(pos.z))<=1884f))return;
        var floor=new Footing(field,new N2(pos.x,-pos.z),new N2(fw.x,-fw.z),scale);
        if(!(MathF.Abs(pos.y-floor.Zero)<.52f))return;
        busy=true;
        try{
            Span<ShoePose> before=stackalloc ShoePose[joints.Length];
            Span<ShoePose> next=stackalloc ShoePose[joints.Length];
            var subset=tall?Leg.LargeJoints:Leg.SmallJoints;
            foreach(int j in subset){
                var bone=joints[j];
                if(!bone||bone.parent!=root)return;
                Quaternion turn=bone.localRotation;
                var pose=new ShoePose{Offset=Read(bone.localPosition),Scale=Read(bone.localScale),Rotation=new(turn.x,turn.y,turn.z,turn.w)};
                if(!pose.Valid)return;
                before[j]=next[j]=pose;
            }
            var pair=tall?Leg.TallPair:Leg.Small;
            var a=Greave.Fit(floor,next,pair[0],slide);
            var b=Greave.Fit(floor,next,pair[1],slide);
            if(!a.Applied&&!b.Applied)return;
            foreach(int j in subset)if(!next[j].Valid||next[j].Scale!=before[j].Scale)return;
            if(!Permit()||source.UnitEntityId!=actor||!source.IsVisible)return;
            int done=0;
            try{
                foreach(int j in subset){Put(joints[j],next[j]);done++;}
            }catch{
                for(int k=0;k<done;k++)if(joints[subset[k]])Put(joints[subset[k]],before[subset[k]]);
                throw;
            }
            int bit=tall?2:1;
            if((contact&bit)==0){
                contact|=bit;
                Log.L.LogInfo("North Vandea uneven ground • "+(tall?"Hektor":"Adrammelech")+" feet fitted");
            }
        }finally{busy=false;}
    }
}
