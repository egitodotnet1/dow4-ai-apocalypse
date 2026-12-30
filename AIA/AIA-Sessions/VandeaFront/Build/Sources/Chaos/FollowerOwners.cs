// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.Linq;
namespace Demeisen.Chaos;

// A detached snapshot of the native links. No simulation objects reach Unity.
internal sealed record RecruitSlot(int Slot,string Marker,bool Pending,bool Provider,int Count,int[] Matches);
internal sealed record RecruitRead(string Failure,RecruitSlot[] Slots) {
    internal static RecruitRead Missing(string why)=>new(why,Array.Empty<RecruitSlot>());
    internal static readonly RecruitRead Empty=new("",Array.Empty<RecruitSlot>());
}

internal sealed class FollowerOwners {
    sealed record Identity(int Slot,int Member,Follower Option);
    readonly Dictionary<int,Identity> remembered=new();
    readonly Dictionary<int,Follower> active=new();
    readonly SortedDictionary<int,Follower> wanted=new();
    readonly HashSet<int> conflict=new();
    readonly Dictionary<int,string> reasons=new();
    readonly HashSet<(string,int)> revoked=new();
    internal readonly HashSet<int> Eligible=new();
    internal bool Any=>wanted.Count!=0||conflict.Count!=0||remembered.Count!=0;
    internal Follower For(int member)=>active.TryGetValue(member,out var f)?f:null;
    internal int Remembered(int place)=>remembered.TryGetValue(place,out var item)?item.Member:-1;
    internal string Receipt(){
        string Value(Follower f){
            if(reasons.TryGetValue(f.place,out var detail))return detail;
            return "pending";
        }
        var rows=wanted.Values.Select(f=>f.marker+"="+Value(f));
        var retained=remembered.Where(p=>!wanted.ContainsKey(p.Key)).Select(p=>p.Value.Option.marker+"=pending-read");
        return string.Join(",",rows.Concat(retained).Concat(conflict.OrderBy(x=>x).Select(x=>"conflict-"+x)));
    }
    void Register(Quartermaster stock,string unit,IEnumerable<string> purchases){
        foreach(string label in purchases){
            if(!stock.Followers.TryGetValue(label,out var f)||f.unit!=unit||conflict.Contains(f.place))continue;
            if(wanted.TryGetValue(f.place,out var first)&&first!=f){
                conflict.Add(f.place);wanted.Remove(f.place);
            }else wanted[f.place]=f;
        }
    }
    // Absence in only one source can be a sample taken during installation.
    // A complete, settled removal retires the specific old pair while alive.
    void Prune(string unit,HashSet<int> living,IReadOnlyDictionary<int,string> native,RecruitRead read){
        revoked.RemoveWhere(pair=>!living.Contains(pair.Item2));
        foreach(var entry in remembered.ToArray()){
            int place=entry.Key;
            var old=entry.Value;
            if(old.Option.unit!=unit||!living.Contains(old.Member)){remembered.Remove(place);continue;}
            bool contradicted=native.TryGetValue(old.Member,out var model)&&!string.IsNullOrEmpty(model)&&model!=old.Option.row;
            bool removed=read.Failure==""&&!conflict.Contains(place)&&
                (!wanted.TryGetValue(place,out var f)||f!=old.Option)&&
                !read.Slots.Any(r=>r.Marker==old.Option.marker||r.Slot==old.Slot&&r.Pending);
            if(contradicted||removed){
                revoked.Add((old.Option.marker,old.Member));
                remembered.Remove(place);
            }
        }
    }
    // The first Horror provider can report the entire purchased group. A
    // singleton in each subsequent provider leaves exactly one member for
    // the first. Never assign by arrival order or by an incidental body ID.
    RecruitRead DistinctHorrors(RecruitRead read,HashSet<int> living,IReadOnlyDictionary<int,string> native){
        var rows=read.Slots;
        if(read.Failure!=""||!Array.Exists(rows,r=>r.Count>1))return read;
        if(conflict.Count>0||wanted.Count==0||wanted.Count>12)return RecruitRead.Missing("set");
        var matched=new RecruitSlot[wanted.Count];
        var identities=new HashSet<int>();
        var slots=new HashSet<int>();
        int i=0;
        foreach(var f in wanted.Values){
            var r=Array.Find(rows,x=>x.Marker==f.marker);
            if(r==null||f.role!="horror"||r.Pending||!r.Provider||r.Slot<0||!slots.Add(r.Slot)||
               r.Count<1||r.Count>matched.Length||r.Count!=r.Matches.Length||
               r.Matches.Distinct().Count()!=r.Count||rows.Count(x=>x.Slot==r.Slot||x.Marker==f.marker)!=1)
                return RecruitRead.Missing("incomplete");
            foreach(int id in r.Matches){
                if(id<=0||!living.Contains(id)||!native.TryGetValue(id,out var model)||model!=f.row)
                    return RecruitRead.Missing("row");
                identities.Add(id);
            }
            matched[i++]=r;
        }
        // Even an extra living candidate makes this mapping non-unique.
        if(identities.Count!=matched.Length||rows.Any(x=>!slots.Contains(x.Slot)&&
                (!x.Pending||x.Matches.Length!=0||x.Count>0)))return RecruitRead.Missing("shared");
        var selected=new int[matched.Length];
        while(identities.Count>0){
            int before=identities.Count;
            for(i=0;i<matched.Length;i++){
                if(selected[i]!=0)continue;
                int only=0;
                foreach(int id in matched[i].Matches)if(identities.Contains(id)){
                    if(only!=0){only=-1;break;}
                    only=id;
                }
                if(only==0)return RecruitRead.Missing("shared");
                if(only>0){selected[i]=only;identities.Remove(only);}
            }
            // An unresolved cycle admits either no assignment or multiple assignments.
            if(before==identities.Count)return RecruitRead.Missing("ambiguous");
        }
        // Check the entire solution before allowing a single new assignment.
        i=0;
        foreach(var f in wanted.Values){
            var r=matched[i];
            int id=selected[i];
            if(id<=0||Conflict(f,r,id)!=null)return RecruitRead.Missing("continuity");
            matched[i++]=r with{Count=1,Matches=new[]{id}};
        }
        return new RecruitRead("",matched);
    }
    string Conflict(Follower f,RecruitSlot link,int id){
        if(revoked.Contains((f.marker,id)))return "pending-stale";
        if(remembered.TryGetValue(f.place,out var old)&&(old.Member!=id||old.Option!=f||old.Slot!=link.Slot))
            return "pending-reassignment";
        if(remembered.Values.Any(v=>v.Option!=f&&(v.Member==id||v.Slot==link.Slot)))return "pending-occupied";
        return null;
    }
    string Inspect(Follower f,RecruitRead read,HashSet<int> living,IReadOnlyDictionary<int,string> native){
        if(read.Failure!="")return "pending-"+read.Failure;
        var slots=read.Slots;
        var link=Array.Find(slots,r=>r.Marker==f.marker);
        if(link==null)return "pending-slot";
        if(link.Slot<0||slots.Count(r=>r.Slot==link.Slot||r.Marker==f.marker)!=1)return "pending-conflict";
        if(link.Pending)return "pending-transition";
        if(!link.Provider)return "pending-provider";
        if(link.Count!=1||link.Matches.Length!=1)return "pending-count";
        int id=link.Matches[0];
        if(id<=0||!living.Contains(id)||!native.TryGetValue(id,out var model)||model!=f.row)return "pending-row";
        if(slots.Count(r=>Array.IndexOf(r.Matches,id)>=0)!=1)return "pending-shared";
        string cause=Conflict(f,link,id);
        if(cause!=null)return cause;
        remembered[f.place]=new Identity(link.Slot,id,f);
        active.Add(id,f);
        return id.ToString();
    }
    internal void Update(Quartermaster stock,string unit,IEnumerable<int> life,IReadOnlyDictionary<int,string> native,
            IEnumerable<string> purchases,bool research,RecruitRead read){
        // The ordinary Raptor, all its reinforcements and its champion share a
        // model identifier. Neither a new id nor an empty position proves a grant.
        var living=new HashSet<int>(life.Where(i=>i>0));
        Eligible.Clear();active.Clear();wanted.Clear();conflict.Clear();reasons.Clear();
        Register(stock,unit,purchases);
        read??=RecruitRead.Missing("read");
        Prune(unit,living,native,read);
        if(unit=="unit_dae_horblu")read=DistinctHorrors(read,living,native);
        foreach(var f in wanted.Values)reasons[f.place]=Inspect(f,read,living,native);
        if(research)foreach(var entry in active)
            if(stock.Pistols.Contains(entry.Value.marker))Eligible.Add(entry.Key);
    }
}
