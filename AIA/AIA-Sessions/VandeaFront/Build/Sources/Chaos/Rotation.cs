// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Adapted within AIA from GuardPlayback/Rotation.cs (5302b8bef249).
using System;
using System.Collections.Generic;

namespace Demeisen.Chaos.Sound;

// One instance per (unit ID, event). Used only on the Unity main thread.
// A queued replacement has not earned a turn until its source is playing.
internal sealed class Rotation {
    readonly Queue<int> due = new();
    readonly Claim[] busy;
    readonly int start;
    readonly int[] misses;
    int finished;
    internal int Rounds { get; private set; }
    internal int Deferred { get; private set; }
    internal Rotation(int count, int first) {
        if (count<=0 || first<0 || first>=count)
            throw new ArgumentOutOfRangeException();
        start=first;
        busy=new Claim[count];
        misses=new int[count];
        Refill();
    }
    void Refill() {
        // A consistently interrupted clip must not silence the whole group.
        // Deferred entries get first chance in the next rotation.
        for(int pass=0;pass<2;pass++)
            for(int i=0;i<busy.Length;i++) {
                int n=(start+i)%busy.Length;
                if((misses[n]>=2)==(pass==0))due.Enqueue(n);
            }
        Array.Clear(misses,0,misses.Length);
        finished=0;
    }
    internal sealed class Claim {
        internal readonly int Index;
        readonly Rotation group;
        internal Claim(Rotation owner,int index) { group=owner;Index=index; }
        internal void Finish(bool playing) { group.Close(this,playing); }
    }
    internal Claim Take() {
        if(due.Count==0)return null; // In-flight handles own the remaining clips.
        int index=due.Dequeue();
        return busy[index]=new Claim(this,index);
    }
    void Close(Claim claim,bool playing) {
        int i=claim.Index;
        if(!ReferenceEquals(busy[i],claim))return;
        busy[i]=null;
        if(!playing){
            if(++misses[i]<2){due.Enqueue(i);return;}
            Deferred++;
        }
        if(++finished==busy.Length){Rounds++;Refill();}
    }
}
