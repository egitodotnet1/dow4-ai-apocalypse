using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

public enum Machine { Valkyrie, Warkopta, Deffkopta, Baneblade, KillBursta }

public readonly record struct VehicleSound(
    Vector3 Ear,Vector3 Centre,Vector3 Velocity,Response Feedback,
    bool AtRest,bool Powered,bool Seat,bool Cabin,float Doors,float Ramp,
    int Passengers=0,float Traverse=0,bool Outside=false,bool CrewInSight=false);

internal enum Cue
{
    Turbine,Thrust,Stream,Idle,Road,Track,Gear,OrkIdle,OrkRoad,Fan,Rotor,Depart,Settle,Dash,
    Pass,Ignition,Brake,Open,Shut,Ram,Return,Stop,Lock,Hit,LaserA,LaserB,Rocket,ShellA,
    ShellB,Siege,BolterA,BolterB,Rearm,RadioA,RadioB,RadioC,BayA,BayB,BayC,BayD,
    KommandoIn,KommandoOut,FlyA,FlyB,BurstaA,BurstaB,ArmourA,ArmourB,End
}

internal readonly record struct Channel(Cue Key,float Gain,float Pitch);
internal readonly record struct Effect(Cue Key,float Gain,float Pitch,Vector3 At);

internal sealed class VehicleMix
{
    internal readonly Channel[] Loop=new Channel[4];
    internal readonly Effect[] Events=new Effect[8];
    internal int Count { get; private set; }
    internal float Interior { get; private set; }
    internal float Cutoff { get; private set; }
    internal float Local { get; private set; }
    internal float Spatial => 1-Local;
    internal float Power => power;
    internal bool Initialized { get; private set; }
    readonly bool flight, greenskin;
    readonly Machine machine;
    VehicleSound last;
    float speed, power, air, open, distance, gain, doppler=1, travel, traverse;
    float lastImpact, gearDelay, boostDelay, contactDelay, passDelay, hitDelay, radioDelay, idleDelay=25;
    float speechGap, boardingDelay, exitDelay, departWindow;
    bool stopped=true;
    bool deploying, folding, forward, closing, fast, revving;
    int accent, radio, countShots;
    const float Pop=.008f;

    internal VehicleMix(Machine kind)
    {
        machine=kind;
        flight=kind is Machine.Valkyrie or Machine.Warkopta or Machine.Deffkopta;
        greenskin=kind is Machine.Warkopta or Machine.Deffkopta or Machine.KillBursta;
        Loop[0]=new(flight ? greenskin ? Cue.Fan : Cue.Turbine : greenskin ? Cue.OrkIdle : Cue.Idle,0,1);
        Loop[1]=new(flight ? greenskin ? Cue.Rotor : Cue.Thrust : greenskin ? Cue.OrkRoad : Cue.Road,0,1);
        Loop[2]=new(flight ? Cue.Stream : Cue.Track,0,1);
        Loop[3]=new(Cue.Gear,0,1);
    }

    // A culled parent can be absent for a whole flight. Forget mechanical
    // transitions until a new visible pose arrives. Preserve speech limits,
    // cadence and call order across visibility changes.
    internal void Hidden()
    {
        Initialized=false;
        Count=0;
        last=default;
        speed=power=air=open=distance=gain=travel=traverse=0;
        Interior=Local=lastImpact=departWindow=0;
        doppler=1;
        deploying=folding=forward=closing=fast=revving=false;
        stopped=true;
        for(int i=0;i<Loop.Length;i++) Loop[i]=new(Loop[i].Key,0,1);
    }

    static float Sat(float a) => Math.Clamp(Safe(a),0,1);

    static float Falloff(float d,float near,float far)
    {
        float t=Sat((d-near)/(far-near));
        float k=1-t*t*(3-2*t);
        float x=Max(0,d-near)/near;
        return k/Sqrt(1+x*x);
    }

    void Step(int slot,float level,float pitch,float dt)
    {
        var old=Loop[slot];
        float target=level*gain;
        float volume=Ease(old.Gain,target,target>old.Gain ? 9 : 5,dt);
        Loop[slot]=new(old.Key,volume,Ease(old.Pitch,Math.Clamp(pitch*doppler,.62f,1.55f),9,dt));
    }

    internal void Tick(float dt,in VehicleSound state)
    {
        Count=0;
        if (!(dt>0) || !float.IsFinite(dt)) return;
        dt=Min(dt,.12f);
        if (!Sane(state.Ear) || !Sane(state.Centre) || !Sane(state.Velocity))
        {
            for (int i=0;i<Loop.Length;i++) Loop[i]=Loop[i] with {Gain=0};
            Initialized=false;
            gain=0;
            return;
        }
        bool crew=state.Seat || state.Cabin;
        float listen=crew ? state.Outside ? .21f : 1 : 0;
        float cover=Max(Sat(state.Doors),Sat(state.Ramp)*.91f);
        Local=Initialized ? Ease(Local,listen,13,dt) : listen;
        open=Initialized ? Ease(open,cover,9,dt) : cover;
        Interior=Local*(1-open*.82f);
        Cutoff=19200-Interior*(state.Seat ? 13700 : 15300);
        float speedNow=state.Velocity.Length();
        speed=Ease(speed,speedNow,7,dt);
        float rpm=state.Powered ? Max(.09f,Sat(state.Feedback.Power)) : 0;
        power=Ease(power,rpm,rpm>power ? 7 : 3.8f,dt);
        air=Ease(air,state.Powered ? 1 : 0,state.Powered ? 5 : 3.1f,dt);
        travel=Ease(travel,Sat(speed/(flight ? 89 : 18)),7,dt);
        traverse=Ease(traverse,Sat(Abs(state.Traverse)/1.05f),9,dt);
        var to=state.Ear-state.Centre;
        distance=to.Length();
        float closingSpeed=distance>.05f ? Dot(state.Velocity,to)/distance : 0;
        float shift=Math.Clamp(closingSpeed/361,-.174f,.19f);
        doppler=Ease(doppler,crew ? 1 : 1+shift,6,dt);
        float outdoor=Falloff(distance,flight ? 33 : 23,flight ? 460 : 325);
        gain=(crew ? 1 : outdoor)*(1-Interior*(state.Seat ? .18f : .32f));
        float tone=machine==Machine.Warkopta ? .795f : machine==Machine.Deffkopta ? 1.09f :
                   machine==Machine.KillBursta ? .91f : 1;
        if (flight)
        {
            float lift=Sat(state.Feedback.Lift);
            float spool=Max(power,travel);
            Step(0,air*(.143f-.082f*travel+.025f*lift),tone*(.83f+.19f*power+.11f*lift),dt);
            Step(1,air*(.013f+.147f*travel+.041f*spool),tone*(.81f+.38f*travel+.09f*spool),dt);
            Step(2,travel*(.107f+open*.102f-Interior*.045f),.73f+travel*.42f,dt);
        }
        else
        {
            float tread=Max(travel,.38f*Sat(state.Feedback.Lift));
            Step(0,air*(.16f-.11f*power),tone*(.86f+.31f*power),dt);
            Step(1,air*(.023f+.15f*Max(travel,power-.19f)),tone*(.78f+.36f*power),dt);
            Step(2,tread*.132f,.76f+.5f*tread,dt);
            Step(3,.119f*traverse,.82f+.29f*traverse,dt);
        }
        if (Initialized) Transitions(dt,state,closingSpeed,crew);
        else lastImpact=Sat(state.Feedback.Impact);
        last=state;
        Initialized=true;
    }

    void Push(Cue key,float volume,float pitch=1,float reach=0)
    {
        float level=volume*(reach>0 ? Falloff(distance,reach,reach*4) : gain);
        if (Count<Events.Length && level>Pop) Events[Count++]=new(key,level,pitch,last.Centre);
    }

    void Transitions(float dt,in VehicleSound state,float approaching,bool crew)
    {
        gearDelay-=dt;
        boostDelay-=dt;
        contactDelay-=dt;
        passDelay-=dt;
        hitDelay-=dt;
        Crew(dt,state,crew);
        float ramp=Sat(state.Ramp),doors=Sat(state.Doors);
        if (ramp>.015f && last.Ramp<=.015f && !deploying) { deploying=true; folding=false; Push(Cue.Ram,.205f); }
        if (ramp<.98f && last.Ramp>=.98f && !folding) { folding=true; deploying=false; Push(Cue.Return,.204f); }
        if (ramp>=.985f && deploying) { deploying=false; Push(Cue.Stop,.289f); }
        if (ramp<=.015f && folding) { folding=false; Push(Cue.Lock,.244f); }
        if (doors>.07f && last.Doors<=.07f && !forward) { forward=true; closing=false; Push(Cue.Open,.203f); }
        if (doors<.91f && last.Doors>=.91f && !closing) { closing=true; forward=false; Push(Cue.Shut,.211f); }
        if (state.Feedback.Impact>.36f && lastImpact<.16f && hitDelay<=0)
        {
            Push(Cue.Hit,.14f+.19f*Sat(state.Feedback.Impact));
            hitDelay=.33f;
        }
        lastImpact=Sat(state.Feedback.Impact);
        if (flight)
        {
            if (state.AtRest!=last.AtRest && contactDelay<=0)
            {
                Push(state.AtRest ? Cue.Settle : Cue.Depart,.178f,greenskin ? .81f : 1);
                contactDelay=1.3f;
            }
            if (!fast && speed>84 && boostDelay<=0)
            {
                fast=true;
                boostDelay=8;
                Push(Cue.Dash,.137f,greenskin ? .88f : 1);
            }
            if (speed<69) fast=false;
            if (!crew && distance<71 && approaching>41 && passDelay<=0)
            {
                Push(Cue.Pass,.213f);
                passDelay=9;
            }
        }
        else
        {
            if (state.Powered && !last.Powered) Push(Cue.Ignition,.19f,greenskin ? .92f : 1);
            if (speed>5.5f) revving=true;
            if (revving && speed<1.45f && gearDelay<=0)
            {
                Push(Cue.Brake,.17f);
                gearDelay=3;
                revving=false;
            }
        }
    }

    // Boarding speech follows a seated soldier. The caller only opts into
    // exterior speech for nearby exposed occupants the local player may see.
    bool HearBay(in VehicleSound s)
    {
        return s.CrewInSight && s.AtRest && distance<17 && open>.45f &&
               (s.Ramp>.45f || s.Doors>.45f);
    }

    internal bool Audible(Cue key)
    {
        if (!Initialized) return false;
        if (last.Seat || last.Cabin) return true;
        return key is >=Cue.BayA and <=Cue.KommandoOut && HearBay(last);
    }

    void Speak(Cue key,float level)
    {
        int before=Count;
        Push(key,level);
        if (Count>before) speechGap=3.55f;
    }

    void Crew(float dt,in VehicleSound state,bool crew)
    {
        radioDelay=Max(0,radioDelay-dt);
        idleDelay=Max(0,idleDelay-dt);
        speechGap=Max(0,speechGap-dt);
        boardingDelay=Max(0,boardingDelay-dt);
        exitDelay=Max(0,exitDelay-dt);
        if (!flight)
        {
            if (speed<.38f) stopped=true;
            if (speed<1.8f) return;
            bool first=stopped || !last.Seat;
            stopped=false;
            if (first && state.Powered && state.Seat && radioDelay==0 && speechGap==0)
            {
                Cue start=greenskin ? Cue.BurstaA : Cue.ArmourA;
                Speak((Cue)((int)start+(radio++&1)),.18f);
                radioDelay=43;
            }
            return;
        }
        // A short boarding line may still be finishing at wheels up. Allow a
        // brief delay then drop the call instead of interrupting or queuing it.
        if (!crew || !state.Powered || state.AtRest) departWindow=0;
        else if (last.AtRest && radioDelay==0) departWindow=1.15f;
        else departWindow=Max(0,departWindow-dt);
        if (speechGap>0) return;
        if (departWindow>0)
        {
            Speak(greenskin ? (Cue)((int)Cue.FlyA+radio%2) : (Cue)((int)Cue.RadioA+radio%3),
                  greenskin ? .185f : .217f);
            radio++;
            radioDelay=41;
            departWindow=0;
            return;
        }
        if (machine==Machine.Deffkopta || !state.AtRest || !(crew || HearBay(state))) return;
        bool hatch=state.Ramp>.45f || state.Doors>.45f;
        bool boarded=hatch && last.Passengers==0 && state.Passengers>0;
        if (!greenskin)
        {
            if (state.Passengers>0 && (idleDelay==0 || (boarded && boardingDelay==0)))
            {
                Speak((Cue)((int)Cue.BayA+accent%4),crew ? .111f : .065f);
                accent++;
                idleDelay=boardingDelay=27+(accent*17)%21;
            }
            return;
        }
        if (boarded && boardingDelay==0)
        {
            Speak(Cue.KommandoIn,crew ? .15f : .083f);
            boardingDelay=30;
        }
        else if (hatch && state.Passengers<last.Passengers && state.Passengers>=0 && exitDelay==0)
        {
            Speak(Cue.KommandoOut,crew ? .15f : .083f);
            exitDelay=30;
        }
    }

    internal Effect Shot(in Discharge shot)
    {
        if (!Initialized || !Sane(shot.Origin) || shot.Weapon is <0 or >4) return default;
        bool a=(countShots++&1)==0;
        Cue key=shot.Weapon switch {
            0 when !greenskin=>a ? Cue.LaserA : Cue.LaserB,1=>Cue.Rocket,
            2=>a ? Cue.ShellA : Cue.ShellB,3=>Cue.Siege,_=>a ? Cue.BolterA : Cue.BolterB };
        bool heavy=shot.Weapon is 2 or 3;
        float volume=heavy ? .476f : shot.Weapon==1 ? .299f : .216f;
        float near=heavy ? 62 : 35;
        float mix=last.Seat || last.Cabin ? 1 : Falloff(Distance(last.Ear,shot.Origin),near,heavy ? 740 : 409);
        float tune=(a ? .975f : 1.013f)*(greenskin ? .91f : 1);
        return new(key,volume*mix*(1-.19f*Interior),tune,shot.Origin);
    }

    internal Effect Hit(float weight)
    {
        if (!Initialized || hitDelay>0) return default;
        hitDelay=.163f;
        return new(Cue.Hit,gain*.32f*Sat(weight),.87f+Sat(weight)*.18f,last.Centre);
    }
}
