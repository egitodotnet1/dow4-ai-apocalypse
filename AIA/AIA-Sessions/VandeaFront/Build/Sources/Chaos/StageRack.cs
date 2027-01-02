// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Shared by the game renderer and stress tests. Budget complete casts before suppressing any pack effect.
using System;
using System.Collections.Generic;
using System.Numerics;
namespace Demeisen.Chaos;
// Simulation spell centres carry x and z. Ignore the overhead collision
// sheet (110.6 m on Barren Frontline) and the catch plane under the map.
// Local walkable hits win over unit tops or the roof of a tall building.
internal struct SpellGround {
    readonly float near;
    float lower,upper;
    public SpellGround(float near){
        this.near=near;
        lower=float.NegativeInfinity;upper=float.PositiveInfinity;
    }
    internal void Consider(float y){
        if(!float.IsFinite(y)||y<=near-52f||y>=near+64f)return;
        if(y<=near+.4f)lower=Math.Max(lower,y);else upper=Math.Min(upper,y);
    }
    internal float Result=>float.IsFinite(lower)&&(!float.IsFinite(upper)||near-lower<=upper-near+1f)?lower:
         float.IsFinite(upper)?upper:near;
}
internal sealed class Film {
    internal readonly string Card;
    internal readonly Vector3 Origin;
    internal readonly float Born,End,LastHit;
    internal readonly Cue[] Plan;
    internal readonly bool Minor;
    internal int Next,Spawned;
    internal bool Retained;
    internal List<(Vector3 pos,float when)> Pillars;
    internal RuneGround Terrain {get;set;}
    internal Film(string id,Vector3 at,float time,Cue[] cues,bool minor,float final=0){
        Card=id;Origin=at;Born=time;Plan=cues;Minor=minor;LastHit=final;
        End=time;foreach(var c in cues)End=Math.Max(End,time+c.End);
    }
    internal bool Near(Vector3 where,float sq){var d=Origin-where;return d.X*d.X+d.Z*d.Z<sq;}
}
internal sealed class StageRack {
    public const int PerFrame=4,MaxLive=108,MinorBudget=22;
    internal readonly List<Film> Items=new();
    readonly List<(float at,int dir)> events=new(768);
    // Long UA damage sequences last beyond the animated column. Retain only value
    // records for successful casts. No Film, terrain, GameObject or texture here.
    internal readonly struct Resonance {
        public readonly string Card;
        public readonly Vector3 Origin;
        public readonly float First,Until,LastSignal;
        public Resonance(string id,Vector3 p,float time,float end,float last){
            Card=id;Origin=p;First=time;Until=end;LastSignal=last;
        }
        public bool Covers(string id,Vector3 p,float time){
            float x=Origin.X-p.X,z=Origin.Z-p.Z;
            return id==Card&&time>=First&&time<=Until&&x*x+z*z<=.25f;
        }
    }
    readonly List<Resonance> late=new(32);
    internal int Remaining=>late.Count;
    internal int Refreshed{get;private set;}
    internal int Merged{get;private set;}
    internal void Commit(Film f){
        if(f.Minor||f.Spawned<1||f.Retained||!float.IsFinite(f.LastHit))return;
        f.Retained=true;
        if(f.LastHit+1f>f.End&&late.Count<96)
            late.Add(new Resonance(f.Card,f.Origin,f.End,f.LastHit+1f,float.NegativeInfinity));
        if(f.Pillars!=null){
            foreach(var spot in f.Pillars){
                if(late.Count>=96)break;
                late.Add(new Resonance(f.Card,spot.pos,spot.when-.08f,spot.when+1f,float.NegativeInfinity));
            }
            f.Pillars=null;
        }
    }
    internal bool Landing(string id,Vector3 pos,float now,float radius){
        if(Owns(id,pos,now))return true;
        if(!float.IsFinite(now+pos.X+pos.Y+pos.Z+radius)||radius<0)return false;
        Sweep(now);
        for(int i=late.Count-1;i>=0;i--){
            var a=late[i];if(!a.Covers(id,pos,now))continue;
            if(now-a.LastSignal<.58f){Merged++;return true;}
            var cues=Score.Aftershock(id,radius,now);
            // Only the cheap local effects can be admitted here. A refusal does not
            // start another full orbital beam for a strike already visualized.
            if(Admit(new Film(id,pos,now,cues,true))){
                Refreshed++;
                late[i]=new Resonance(id,a.Origin,a.First,a.Until,now);
            }else Merged++;
            return true;
        }
        return false;
    }
    internal void Clear(){Items.Clear();events.Clear();late.Clear();Refreshed=Merged=0;}
    internal bool Owns(string id,Vector3 pos,float now){
        foreach(var f in Items)if(!f.Minor&&f.Spawned>0&&id==f.Card&&f.Born<=now&&now<=Math.Min(f.LastHit+1,f.End)&&f.Near(pos,.25f))return true;
        return false;
    }
    internal void Sweep(float now){
        for(int j=Items.Count-1;j>=0;j--)if(Items[j].End<=now)Items.RemoveAt(j);
        for(int j=late.Count-1;j>=0;j--)if(late[j].Until<now)late.RemoveAt(j);
    }
    internal bool Admit(Film film){
        if(!float.IsFinite(film.Born+film.End+film.Origin.X+film.Origin.Y+film.Origin.Z)||film.Plan.Length==0)return false;
        Sweep(film.Born);events.Clear();
        int count=0;
        void Window(Film f){
            foreach(var c in f.Plan){
                float end=f.Born+c.End;
                if(end<=film.Born)continue;
                events.Add((Math.Max(film.Born,f.Born+c.Start),1));events.Add((end,-1));
            }
        }
        foreach(var f in Items)if(f.Minor==film.Minor){
            if(++count>=(film.Minor?6:3))return false;
            if(film.Minor&&f.Card==film.Card&&film.Born-f.Born<.55f&&f.Near(film.Origin,12.25f))return false;
            Window(f);
        }
        Window(film);events.Sort();
        int used=0,cap=film.Minor?MinorBudget:MaxLive-MinorBudget;
        foreach(var e in events)if((used+=e.dir)>cap)return false;
        Items.Add(film);return true;
    }
    internal void Play(float now,int live,Action<Film,Cue,float> spawn,Action<Film> finish){
        Sweep(now);
        int room=Math.Min(PerFrame,MaxLive-live);
        for(int pass=0;pass<2&&room>0;pass++){
            while(room>0){
                Film first=null;float earliest=float.PositiveInfinity;
                foreach(var f in Items){
                    if(f.Minor!=(pass==1))continue;
                    while(f.Next<f.Plan.Length){
                        var c=f.Plan[f.Next];
                        if(f.Born+c.End<=now||f.Minor&&f.Born+c.Start+.29f<now){f.Next++;continue;}
                        var due=f.Born+c.Start;
                        if(due<=now&&due<earliest){earliest=due;first=f;}
                        break;
                    }
                }
                if(first==null)break;
                var cue=first.Plan[first.Next++];
                room--;spawn(first,cue,now);
                if(!first.Minor&&!first.Retained&&first.Spawned>0)Commit(first);
                if(first.Next==first.Plan.Length)finish(first);
            }
        }
    }
}

