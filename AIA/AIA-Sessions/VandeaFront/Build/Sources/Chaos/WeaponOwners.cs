// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.Linq;
namespace Demeisen.Chaos;

// Bind a paid position to a living entity. A render lease can be missing,
// repeated or out of order. Only the simulation roster can free a position.
internal sealed class WeaponOwners {
    readonly SortedDictionary<int,int> held=new();
    readonly Dictionary<int,int> ranks=new();
    readonly HashSet<int> allowed=new();
    readonly Dictionary<int,int> visuals=new();
    internal readonly string Code;
    internal readonly int Slot;
    internal WeaponOwners(string code,int slot){Code=code;Slot=slot;}
    internal bool Live(int id)=>allowed.Contains(id);
    internal int Rank(int id)=>ranks.TryGetValue(id,out var n)?n:-1;
    internal string Ledger()=>string.Join(",",held.Select(p=>p.Key+"="+p.Value));
    internal bool Update(IEnumerable<int> life,HashSet<int> leaders,bool usePistols,int[] positions,bool known=true){
        allowed.Clear();ranks.Clear();visuals.Clear();
        foreach(var member in life)if(member>=0)allowed.Add(member);
        if(!known){
            // No effect until reconfirmed. Vacate only on a real loss.
            var lost=held.Where(x=>!Live(x.Value)).Select(x=>x.Key).ToArray();
            foreach(int place in lost)held.Remove(place);
            return lost.Length!=0;
        }
        var free=new SortedSet<int>(allowed);
        if(usePistols)free.ExceptWith(leaders);
        bool changed=false;
        // Retain surviving holders even when an earlier position is vacated or a
        // lower numbered model is added by reinforcement.
        foreach(int place in held.Keys.ToArray()){
            if(Array.BinarySearch(positions,place)>=0&&free.Remove(held[place]))continue;
            held.Remove(place);changed=true;
        }
        for(int j=0;j<positions.Length;j++){
            int place=positions[j];
            if(!held.TryGetValue(place,out int id)){
                if(free.Count==0)continue;
                id=free.Min;free.Remove(id);
                held.Add(place,id);changed=true;
            }
            ranks.Add(id,j);
        }
        return changed;
    }
    // A model and its replacement can overlap for one frame. Use the visible
    // lease first, then the newest serial. Never choose a different member.
    internal void Offer(int id,int serial,bool visible){
        if(!Live(id)||serial<0)return;
        int score=visible?serial:int.MinValue+serial;
        if(!visuals.TryGetValue(id,out var prior)||score>prior)visuals[id]=score;
    }
    internal bool Matches(int id,int serial)=>serial>=0&&visuals.TryGetValue(id,out var score)&&(score&int.MaxValue)==serial;
    internal string Models()=>string.Join(",",held.Select(p=>p.Key+"="+p.Value+"@"+
        (visuals.TryGetValue(p.Value,out var s)?(s&int.MaxValue).ToString():"missing")));
}
