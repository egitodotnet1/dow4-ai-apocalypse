// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;

namespace NorthVandea;
internal readonly record struct GroundMark(float X,float Z) {
    internal bool Good=>float.IsFinite(X)&&float.IsFinite(Z)&&Math.Abs(X)<=Survey.FieldMetres*.5&&Math.Abs(Z)<=Survey.FieldMetres*.5;
    internal float Distance2(GroundMark other)=>(X-other.X)*(X-other.X)+(Z-other.Z)*(Z-other.Z);
    internal static GroundMark Site(int index){
        var (x,z)=Survey.Site(index);
        return new((float)x,(float)z);
    }
}
internal sealed record Hull(string Id,string Place,string[] Tech);
internal enum Aim { Hold, Vault, Temple, Snow, Camp, North, South }
internal readonly record struct Front(int Slot,int Allies,int Enemies,int Owned,int VisibleSites,bool West,bool South) {
    internal bool Ally(int who)=>(Allies&(1<<(who-1)))!=0;
    internal bool Secured(int site)=>(Owned&(1<<(site-1)))!=0;
    internal bool Exists(int site)=>(VisibleSites&(1<<(site-1)))!=0;
    internal bool Good=>Slot>=1&&Slot<=4&&Ally(Slot)&&(Allies&Enemies)==0&&Enemies!=0&&
        (Slot==1?Allies==1&&Enemies<=14:Enemies==1&&(Allies&1)==0);
    internal bool Open(int site)=>site==2?West:site==3&&South;
    internal int Near=>Slot==4?3:2;
    internal int Far=>5-Near;
    internal bool CanSend(int site)=>Exists(site)&&(Slot!=1||site==1||Open(site));
    internal static GroundMark Target(Aim aim)=>aim switch{
        Aim.Vault or Aim.Temple or Aim.Snow=>GroundMark.Site((int)aim),
        Aim.Camp=>NorthernArmy.Home[0],
        _=>default
    };
    // Intent uses public start and post locations. The behaviour system acquires
    // its own contacts. No lookup of the enemy roster or any hidden entity.
    internal Aim Scout(int n){
        if(!Good||n<0)return Aim.Hold;
        if(Slot==1){
            if(n==0||!Secured(1))return Exists(1)?Aim.Vault:Aim.Hold;
            if(n==1&&West&&!Secured(2)&&Exists(2))return Aim.Temple;
            if(South&&!Secured(3)&&Exists(3))return Aim.Snow;
            if(West&&!Secured(2)&&Exists(2))return Aim.Temple;
            return Aim.Hold;
        }
        if(n==0&&Exists(Near))return (Aim)Near;
        bool unsupported=Far==3?!Ally(4):!(Ally(2)||Ally(3));
        // Keep a small independent element on the flank. Slot two relieves
        // the southerners. Never send all three armies to the same neutral site.
        if(Exists(Far)&&!Secured(Far)&&(unsupported||Slot==2||!Exists(Near)))return (Aim)Far;
        if(!Secured(Near)&&Exists(Near))return (Aim)Near;
        if((West||South)&&!Secured(1)&&Exists(1))return Aim.Vault;
        return Aim.Hold;
    }
    internal Aim Main(int index,bool heavy){
        if(!Good)return Aim.Hold;
        if(Slot==1){
            if(!Secured(1))return Exists(1)?Aim.Vault:Aim.Hold;
            if(index%4==1&&West&&Exists(2)&&!Secured(2))return Aim.Temple;
            if(index%4==2&&South&&Exists(3)&&!Secured(3))return Aim.Snow;
            // The two landward shoulders are inside the castle. They do not
            // block the passage's swept clearance when the AI closes a gate.
            return (index&1)==0?Aim.North:Aim.South;
        }
        if(West||South){
            if(!Secured(1)&&Exists(1)&&!heavy&&(index%3==0||Slot==3&&index%3!=1))return Aim.Vault;
            return Aim.Camp;
        }
        if(Exists(Near)&&!Secured(Near))return (Aim)Near;
        if(Exists(Far)&&!Secured(Far))return (Aim)Far;
        return Exists(Near)?(Aim)Near:Aim.Hold;
    }
    internal GroundMark Position(Aim aim)=>aim switch{
        Aim.North=>new(1020,-1568),
        Aim.South=>new(1524,-1030),
        _=>Target(aim)
    };
}
internal readonly record struct FileMember(int Entity,nint Life,GroundMark Feet,bool Line,bool Mobile,bool Ours,string Key);
internal readonly record struct Posting(nint Life,Aim Aim,int Next,int Issued,GroundMark Target,int Seen);

internal sealed class Detachment {
    internal readonly List<FileMember> People=new(64);
    internal readonly Dictionary<int,Posting> Sent=new(128);
    readonly List<int> old=new(64);
    internal bool Open;
    internal int Due,Reports,Accepted,Scans,Refused,Claims;
    internal bool Eligible(in FileMember unit,GroundMark target,int tick,int hz,float stop=13){
        if(!unit.Feet.Good||!target.Good||unit.Entity<=0||unit.Life==0)return false;
        bool prior=Sent.TryGetValue(unit.Entity,out var last)&&unit.Life==last.Life;
        if(!unit.Mobile&&(!unit.Ours||!prior))return false;
        // A confirmed former assignment to the far side of a sealed boundary
        // has to be recalled even if we are already close to the new position.
        bool redirected=unit.Ours&&prior&&Shoulder.Inside(last.Target)!=Shoulder.Inside(target);
        if(!redirected&&target.Distance2(unit.Feet)<stop*stop)return false;
        if(!prior)return true;
        if(last.Target==target&&(!unit.Mobile||last.Next>tick))return false;
        return tick-last.Issued>=(redirected?1:hz*2);
    }
    internal void Remember(in FileMember u,int now,int hz,Aim aim,GroundMark at,bool accepted){
        if(!accepted){Refused++;return;}
        Sent[u.Entity]=new(u.Life,aim,now+hz*14,now,at,now);
        Accepted++;
    }
    // This is only called following a fresh pointer, entity and active destination check.
    // Keep the original order and cooldown. Never renew expired or replaced orders.
    internal void Observe(in FileMember unit,int now){
        if(unit.Ours&&Sent.TryGetValue(unit.Entity,out var p)&&p.Life==unit.Life)
            Sent[unit.Entity]=p with{Seen=now};
    }
    internal void Clean(int tick,int hz){
        if(Sent.Count<96&&Scans%12!=0)return;
        old.Clear();
        foreach(var kv in Sent)if((long)tick-kv.Value.Seen>300L*hz)old.Add(kv.Key);
        foreach(int key in old)Sent.Remove(key);
        if(Sent.Count>1024)Sent.Clear();
    }
    internal static int Captain(FileMember a,FileMember b)=>a.Entity.CompareTo(b.Entity);
}

// A saved proposal is advisory only. No change to stock, limits or existing orders.
// A viable army can defer some reinforcements. A depleted one rebuilds first.
internal sealed class WarChest {
    internal int LastOffer,Expire,Rest,Tries,Entity,Order,LastGain,NextLine,NextArmour;
    internal float Remaining,Spare;
    internal Hull Priority;
    internal bool Save(int now,int hz,Hull k,int id,int order,float r,float p,int line,float spare){
        if(now<Rest||!float.IsFinite(r+p)||r<0||p<0||r>1500||p>440||line<3)return false;
        // Prices and population room are live readbacks. No slots are
        // reserved with the engine. A recent casualty can free a berth.
        if(!float.IsFinite(spare))return false;
        Spare=spare;
        float remaining=r+2*p+Math.Max(0,-spare)*8f;
        if(Priority==null){
            if(line<5)return false;
            Priority=k;Entity=id;Order=order;Expire=now+600*hz;
            NextLine=now;NextArmour=now+144*hz;
            Remaining=remaining;LastGain=now;
        }
        if(remaining+24<=Remaining){Remaining=remaining;LastGain=now;}
        return Priority==k&&Entity==id&&Order==order;
    }
    internal bool Continue(int now,int hz,float r,float p,int line,bool sameProducer,float bodies){
        if(Priority==null||!float.IsFinite(r+p)||r+p<=0)return true;
        if(line>=5&&bodies>Spare)return false;
        // One cheap replacement every other 12 s production pass. Lift that
        // limit immediately if a fight thins the line. Keep the foundry clear.
        if(r<=68&&p<12){
            if(line<5)return !sameProducer;
            if(sameProducer||now<NextLine)return false;
            NextLine=now+24*hz;
            return true;
        }
        // Periodic opportunity for independent armoured support.
        if(sameProducer||now<NextArmour||Remaining>925||r>=225)return false;
        NextArmour=now+144*hz;
        return true;
    }
    internal bool Bid(int now,int hz,Hull k){
        if(now<Rest||Priority!=null&&Priority!=k||now-LastOffer<12*hz)return false;
        LastOffer=now;Priority=null;Expire=0;Rest=now+36*hz;Tries++;
        return true;
    }
    internal void Cancel(int now,int hz){
        if(Priority!=null)Rest=Math.Max(Rest,now+45*hz);
        Priority=null;Expire=0;
    }
}
