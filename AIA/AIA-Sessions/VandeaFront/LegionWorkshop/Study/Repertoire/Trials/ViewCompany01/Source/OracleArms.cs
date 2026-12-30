// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Numerics;
namespace Demeisen.Chaos;

// Four independent joint chains in the supplied Oracle library. Each channel
// rotates only its own arm over the moving chassis. No target or damage API.
internal sealed partial class OracleArms {
    internal readonly record struct Cue(int Slot,float Release,int A,int B,int C,int[] Morph);
    sealed class Gesture {
        internal readonly Cue Bind;
        readonly Track take;
        float clock,primed,fading,attack,latched;
        bool live,played;
        internal float Time=>clock;
        internal float Amount {get;private set;}
        internal Gesture(Cue shot,Library main,Library extra){
            Bind=shot;
            take=shot.Slot<4?main.Tracks[shot.Slot]:extra.Tracks[shot.Slot-2];
            if(take==null||MathF.Abs(take.Duration-3f)>.0001f||
               Bind.C<0||Bind.C>=main.Parent.Length||Bind.A<0||Bind.B<=Bind.A||Bind.C<=Bind.B||
               main.Parent[Bind.C]!=Bind.B||main.Parent[Bind.B]!=Bind.A)
                throw new InvalidDataException("Oracle arm ownership");
        }
        internal void Signal(bool prepare){
            // A sustained stream may report many impacts on the same charge.
            // No restart or cumulative recoil within the three-second action.
            if(played&&live)return;
            if(!live){clock=primed=attack=latched=fading=0;live=true;played=false;}
            if(!prepare){
                played=true;
                // A first visible launch can arrive without a warm-up. Catch
                // up continuously instead of skipping across the whole windup.
                latched=Math.Clamp((Bind.Release-clock)/.185f,1,5.5f);
            }
        }
        static float Ease(float t){
            t=Math.Clamp(t,0,1);
            return t*t*(3-2*t);
        }
        internal void Tick(float dt,ActionId command,Pose[] next){
            if(!live)return;
            if(!played){
                primed+=dt;
                if(primed>Bind.Release+.52f||command==ActionId.Idle&&primed>.18f)fading+=dt;
                clock=MathF.Min(clock+dt,Bind.Release-.055f);
            }else{
                fading=MathF.Max(0,fading-dt);
                float step=MathF.Min(dt,MathF.Max(0,Bind.Release-clock)/latched);
                clock+=step*latched+(dt-step);
            }
            attack+=dt;
            Amount=Ease(attack/.2f)*Ease((take.Duration-clock)/.65f)*Ease(1-fading/.2f);
            if(clock>=take.Duration||fading>=.2f){
                live=played=false;Amount=0;clock=0;return;
            }
            float sample=clock*take.Fps;
            int i=Math.Min((int)sample,take.Count-2);
            void Apply(int j){
                var a=take.Data[i*next.Length+j];
                var b=take.Data[(i+1)*next.Length+j];
                var q=Quaternion.Slerp(a.Q,b.Q,sample-i);
                var prev=next[j];
                next[j]=new Pose(prev.P,Quaternion.Normalize(prev.Q*Quaternion.Slerp(Quaternion.Identity,q,Amount)),prev.S);
            }
            Apply(Bind.A);Apply(Bind.B);Apply(Bind.C);
        }
        internal void Write(Iris field,Span<float> weights){
            if(Amount>0)field.Mix(Bind.Slot,clock,Amount,Bind.Morph,weights);
        }
    }
    readonly Gesture[] hands;
    ActionId before;
    internal OracleArms(Library main,Library extra){
        if(!main.Parent.AsSpan().SequenceEqual(extra.Parent))throw new InvalidDataException("Oracle support pose");
        hands=new Gesture[4];
        for(int i=0;i<hands.Length;i++)hands[i]=new Gesture(Keys[i],main,extra);
    }
    internal void Signal(string family,bool charge){
        int j=family switch {"Change"=>0,"Claws"=>1,"Firebolt"=>2,"WarpFlame"=>3,_=>-1};
        if(j>=0)hands[j].Signal(charge);
    }
    internal void Tick(float dt,ActionId intent,Pose[] pose){
        if(intent!=before){
            // While acquiring, prepare the appropriate arm only. A switch of
            // order cannot create any discharge, even in the presentation.
            if(intent==ActionId.Fire)hands[0].Signal(true);
            if(intent==ActionId.Strike)hands[1].Signal(true);
            before=intent;
        }
        foreach(var g in hands)g.Tick(dt,intent,pose);
        WeightShift(pose);
    }
    internal float Weight(int j)=>hands[j].Amount;
    internal float At(int j)=>hands[j].Time;
    internal void Write(Iris bank,Span<float> weights){
        foreach(var g in hands)g.Write(bank,weights);
    }
}
