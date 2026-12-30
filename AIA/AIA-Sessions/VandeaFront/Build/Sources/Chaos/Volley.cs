// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using V=System.Numerics.Vector3;
namespace Demeisen.Chaos;
internal readonly record struct Channel(int Round,int Owner,int Weapon,int Barrel);
internal sealed record Shooter(Channel Id,int Squad,int Member,int Model,Loadout Gear,Round Ammo,int Nozzle,string Host);
internal enum Link {Missing,Exact,Estimated,Ambiguous,Continuing,Endpoint}
internal sealed class Salvo {
    internal int Serial,Target,Tick;
    internal float Born,Until,Arrival;
    internal V Initial,End;
    internal Shooter From;
    internal Flight Visual;
    internal string Method;
    internal bool Stream,Finished,Miss,NativeImpact;
}
// Resolve a later hit using the equipment at fire time. A purchase, a second barrel and a second
// target cannot overwrite the earlier shot. Same-source bursts can still be ambiguous in the events.
internal sealed class Volley {
    internal const int Capacity=1536;
    readonly List<Salvo> log=new();
    int serial;
    internal int Count=>log.Count;
    internal void Clear()=>log.Clear();
    internal void Prune(float when){
        for(int i=log.Count-1;i>=0;i--)if(when>log[i].Until)log.RemoveAt(i);
    }
    internal Salvo Fire(Shooter source,int target,int tick,float now,V p,V q,string via,bool stream,bool miss,float span=0){
        var r=source.Ammo;
        if(log.Count>=Capacity){Prune(now);if(log.Count>=Capacity)log.RemoveAt(0);}
        float travel=r.speed>0?V.Distance(p,q)/r.speed:0;
        if(r.delivery=="lob")travel=Math.Max(.42f,travel*1.4f);
        if(!stream&&span>0&&span<12&&!r.Beam)travel=span;
        var s=new Salvo{From=source,Serial=++serial,Target=target,Tick=tick,Born=now,
            Initial=p,End=q,Method=via,Stream=stream,Miss=miss,Arrival=now+travel,
            Until=now+(stream?Math.Clamp(span+.9f,2.5f,25f):Math.Clamp(travel+1.4f,2.25f,12f))};
        log.Add(s);return s;
    }
    internal Salvo Open(Channel id,float now){
        for(int i=log.Count-1;i>=0;i--){
            var s=log[i];
            if(s.Stream&&!s.Finished&&s.From.Id==id&&now<=s.Until)return s;
        }
        return null;
    }
    internal Salvo Match(Channel id,int target,float now,V position,bool persistent,bool missed,out Link how){
        how=Link.Missing;
        if(persistent){
            var current=Open(id,now);
            if(current!=null){how=Link.Continuing;return current;}
        }
        Salvo pick=null,atPoint=null;
        int endpoints=0;
        float best=float.MaxValue,second=float.MaxValue;
        for(int i=0;i<log.Count;i++){
            var s=log[i];
            if(s.From.Id!=id||s.Finished||s.Stream||s.Miss!=missed||s.Born>now+.002f||now>s.Until)continue;
            if(target>=0&&s.Target>=0&&target!=s.Target)continue;
            float diff=V.Distance(s.End,position);
            if((target<0||s.Target<0)&&diff>8)continue;
            // The host can dispatch the next shot on the same frame as the
            // previous contact. The visual family may have a different speed
            // from the simulation weapon. Prefer a unique, matching world
            // endpoint on the same channel and victim over a predicted time.
            if(target>=0&&s.Target==target&&diff<.0005f){endpoints++;atPoint=s;}
            float cost=Math.Abs(now-s.Arrival)+Math.Min(diff,20)*.15f;
            if(cost<best){second=best;best=cost;pick=s;}
            else if(cost<second)second=cost;
        }
        if(endpoints==1&&second<float.MaxValue){
            atPoint.Finished=true;
            how=Link.Endpoint;return atPoint;
        }
        if(pick!=null){
            how=second-best<.018f?Link.Ambiguous:second<float.MaxValue||target<0||pick.Target<0?Link.Estimated:Link.Exact;
            pick.Finished=true;
        }
        return pick;
    }
}

