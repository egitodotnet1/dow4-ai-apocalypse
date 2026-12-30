// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.Linq;
namespace NorthVandea;

// Site identity uses the native post entity, not a nearest squad or a marker.
// Numeric owners in this layer are real battle slots. Resolve allies separately.
internal readonly record struct Holder(int Entity,int Slot) {
    internal bool Occupied=>Entity>0&&Slot is >=1 and <=4;
}
internal readonly record struct Posts(Holder Vault,Holder Temple,Holder Snow){
    internal Holder At(int place)=>place switch {1=>Vault,2=>Temple,3=>Snow,_=>default};
    internal int With(int alliance){
        static bool Allied(Holder h,int mask)=>h.Occupied&&((1<<(h.Slot-1))&mask)!=0;
        return (Allied(Vault,alliance)?1:0)|(Allied(Temple,alliance)?2:0)|(Allied(Snow,alliance)?4:0);
    }
    internal bool Permits(int teamMask){
        int owned=With(teamMask);
        return teamMask>0&&teamMask<=15&&TitanAccess.CanOrder(1,owned&1,(owned>>1)&1,(owned>>2)&1);
    }
}
internal sealed class MusterSites {
    readonly Holder[] list=new Holder[3];
    internal static bool IsPoint(string name)=>name=="bdg_com_requisition_s1"||
        name!=null&&name.StartsWith("bdg_",StringComparison.Ordinal)&&name.Contains("_listeningpost_",StringComparison.Ordinal);
    internal void Begin()=>Array.Clear(list);
    internal void Note(int entity,string kind,double x,double z,int owner){
        if(entity<=0||!IsPoint(kind)||!double.IsFinite(x+z))return;
        for(int i=0;i<3;i++){
            var (a,b)=Survey.Site(i+1);
            if((x-a)*(x-a)+(z-b)*(z-b)>=16)continue;
            var found=new Holder(entity,owner is >=1 and <=4?owner:0);
            if(list[i].Entity==0)list[i]=found;
            else if(list[i]!=found)list[i]=new(-1,0);
            break;
        }
    }
    internal Posts Resolve(){
        // One entity cannot own two objective slots. This also catches partial
        // remove/add pairs when replacing the point with an upgraded listening post.
        for(int i=0;i<2;i++){
            int entity=list[i].Entity;
            if(entity<=0)continue;
            for(int j=i+1;j<3;j++)
                if(entity==list[j].Entity)list[i]=list[j]=new(-1,0);
        }
        return new(list[0],list[1],list[2]);
    }
}

internal static class Commissions {
    // Names verified in the private GM019 and Guard roster. Do not apply this rule
    // to the ordinary tanks, spell proxies, the hidden Titania or arbitrary mods.
    internal static readonly string[] Roster={
        "unit_warhound","unit_reaver","unit_warlord",
        "unit_am_titan_warhound","unit_am_titan_reaver","unit_am_titan_warlord",
        "unit_am_titan_lucius","unit_am_titan_sinister","unit_am_titan_banelord",
        "unit_am_titan_warmaster","unit_am_titan_bellum","unit_am_titan_movario"};
    internal static string Titan(string option){
        if(string.IsNullOrEmpty(option))return null;
        foreach(var key in Roster){
            if(!option.EndsWith(key,StringComparison.Ordinal))continue;
            int i=option.Length-key.Length;
            if(i==0||option[i-1] is ':' or '_' or '/')return key;
        }
        return null;
    }
}

internal enum GateDirective { None,Lower,Raise,Waiting,RelayHeld,Offline }
internal readonly record struct Leaves(GatePose West,GatePose South,int WestProgress,int SouthProgress){
    internal GatePose At(GateId id)=>id==GateId.West?West:South;
    internal static GatePose Down(GateId id)=>new(id,GatePhase.Open,100,true,-50.25,false);
    internal static Leaves Open=>new(Down(GateId.West),Down(GateId.South),0,0);
    internal float[] Motion()=>new[]{(float)West.OffsetY,(float)South.OffsetY,West.Visible?1f:0f,South.Visible?1f:0f};
}

// Capture the Temple to wind down the western shutter or the Snowfield for
// the south. Capture transfers the circuit, not ownership of the garrison.
// The outer post must be held continuously by the assailants. The effect only
// lowers the gate. Never award a fake hit, assign a victim or spawn a free gun.
internal sealed class GateWatch {
    internal const int OverrideSeconds=12;
    readonly Gate[] leaves;
    readonly int hz;
    readonly int[] force={0,0},waiting={0,0},quiet={0,0};
    readonly IPassage controller;
    long last;
    internal int TimeOut=>hz*4;
    internal bool Stalled=>waiting[0]>=TimeOut||waiting[1]>=TimeOut;
    internal GateWatch(IPassage verified,int rate,int created){
        if(rate<1||rate>300||created<0)throw new ArgumentOutOfRangeException();
        controller=verified??throw new ArgumentNullException();
        hz=rate;last=created;
        leaves=new[]{new Gate(GateId.West,controller),new Gate(GateId.South,controller)};
    }
    int Progress(int i)=>force[i]*100/(OverrideSeconds*hz);
    internal Leaves Present()=>new(leaves[0].Snapshot(),leaves[1].Snapshot(),Progress(0),Progress(1));
    internal GateDirective Order(int issuer,GateId id){
        if(issuer!=Survey.Defender||!Enum.IsDefined(id)||Stalled)return GateDirective.Offline;
        int k=(int)id;
        var door=leaves[k];
        if(door.Phase is GatePhase.Breached or GatePhase.Breaching)return GateDirective.Offline;
        if(door.Phase==GatePhase.Open&&Progress(k)==100)return GateDirective.RelayHeld;
        bool lower=door.Phase==GatePhase.Sealed;
        if(!door.Operate(issuer))return GateDirective.Waiting;
        quiet[k]=0;
        return lower?GateDirective.Lower:GateDirective.Raise;
    }
    internal void Step(int now,Posts posts,bool unattended){
        if(now<last)throw new InvalidOperationException("battle clock rewound");
        if(now==last)return;
        // A resume cannot manufacture progress for ticks the simulation didn't see.
        bool adjacent=now-last==1;
        int delta=(int)Math.Min(now-last,Math.Max(1,hz/4));
        last=now;
        for(int i=0;i<2;i++){
            var door=leaves[i];
            var post=posts.At(2+i);
            bool foe=post.Occupied&&post.Slot!=Survey.Defender;
            force[i]=foe&&adjacent?Math.Min(OverrideSeconds*hz,force[i]+1):0;
            bool strip=Progress(i)==100;
            if(door.Phase==GatePhase.Sealed&&strip)Order(Survey.Defender,door.Id);
            // Unattended garrisons close an uncontested approach only with a
            // friendly post. A neutral state never snaps a shutter onto traffic.
            if(unattended&&door.Phase==GatePhase.Open&&post.Occupied&&!foe){
                quiet[i]=adjacent?quiet[i]+1:0;
                if(quiet[i]>=6*hz){
                    Order(Survey.Defender,door.Id);
                    quiet[i]=0;
                }
            }else quiet[i]=0;
            var prior=door.Phase;
            if(prior is GatePhase.Breached or GatePhase.Open or GatePhase.Sealed){waiting[i]=0;continue;}
            door.Advance((double)delta/hz);
            if(door.Phase!=prior){waiting[i]=0;continue;}
            // The controller will return both to open if the mesh revision
            // never arrives, or if a soldier enters a closing sweep and stays.
            waiting[i]=Math.Min(TimeOut,waiting[i]+delta);
        }
    }
}
