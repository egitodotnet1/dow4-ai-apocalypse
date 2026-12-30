using System;
using UnityEngine;
using Princeps.Field;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Princeps.Ground;

// Short local foley only. No edits to any mixer group, global volume, game asset or enemy audio.
internal sealed class Feedback
{
    internal Fusillade FieldSound;
    readonly AudioSource sound;
    readonly AudioClip[] effects;
    int steps,landings,dashes,slides,hands,strokes;
    bool ready,reloading,rail;
    Weapon previousGun;
    float progress,heard=-100,again;
    Runner previous;
    internal Feedback(Objects owner,GameObject body)
    {
        sound=body.AddComponent<AudioSource>();
        sound.playOnAwake=false;
        sound.spatialBlend=.05f;
        sound.dopplerLevel=0;
        var choices=Enum.GetValues<Cue>();
        effects=new AudioClip[choices.Length];
        foreach(var name in choices)
        {
            float[] data=Foley.Render(name);
            var clip=owner.Keep(AudioClip.Create("Princeps "+name,data.Length,1,Foley.Rate,false));
            Il2CppStructArray<float> samples=data;
            if(!clip.SetData(samples,0)) throw new InvalidOperationException("Audio "+name);
            effects[(int)name]=clip;
        }
    }

    void Play(Cue what,float volume)=>sound.PlayOneShot(effects[(int)what],FootfallGain.Adjust(what,volume));
    void Beat(ReloadBeat step,float before,float now)
    {
        if(before<step.At && now>=step.At)Play(step.Sound,step.Gain);
    }
    internal void Tick(Runner r,Control pilot)
    {
        bool outside=pilot?.PassengerStep==true;
        bool mounted=pilot?.Mounted==true;
        // A short response to actual, attributed DW4 damage. Collapse multiple
        // pellets and squad mates arriving together, never infer a hit from a click.
        if(pilot?.Bound==true && !pilot.Passenger && pilot.ConfirmedAt>heard)
        {
            heard=pilot.ConfirmedAt;
            float now=Time.unscaledTime;
            if(now>=again && now-heard<.13f)
            {
                again=now+.155f;
                Play(Cue.Impact,.189f);
                if(Record.Inspect)Record.Event("hitSound",$"squad={pilot.Id} age={now-heard:0.000}");
            }
        }
        if(r.Release.HasValue && !mounted)
        {
            var cue=r.Gun switch
            {
                Weapon.Pistol=>Cue.Sidearm,Weapon.Lasgun=>Cue.Las,Weapon.Bolter=>Cue.Bolt,Weapon.Plasma=>Cue.Plasma,_=>Cue.Rifle
            };
            if(FieldSound?.Personal(sound,r)!=true)Play(cue,(pilot?.Bound==true?.55f:.69f)*(r.Automatic?.58f:1));
        }
        if(previous==r && !mounted)
        {
            if(r.Strokes!=strokes && r.Cutting)Play(r.StrongCut?Cue.Thrust:Cue.Slash,.328f);
            if(r.Steps!=steps && r.Slide<.1f) Play(r.Body==FrameClass.Marine?Cue.Armour:
                (r.Steps&1)==0?Cue.Boot:Cue.LeftBoot,.235f+.193f*r.Run-.123f*r.Crouch);
            if(r.Landings!=landings) Play(Cue.Land,.415f);
            if(r.Equipped!=ready) Play(Cue.Latch,.31f);
            if(r.Loading)
            {
                float from=reloading && previousGun==r.Gun?progress:0;
                var plan=r.CyclePlan;
                Beat(plan.Withdraw,from,r.Reload);
                Beat(plan.Contact,from,r.Reload);
                Beat(plan.Seat,from,r.Reload);
                Beat(plan.Finish,from,r.Reload);
            }
            if(r.Slides!=slides) Play(Cue.Slide,.256f);
            if(r.Dashes!=dashes) Play(Cue.Burst,.315f);
            if(r.Climbs!=hands) Play(Cue.Grip,.351f);
        }
        if(pilot?.HoldActive==true)
        {
            if(previous!=r) Play(Cue.Latch,.32f);
            else if(r.Steps!=steps)
            {
                float gain=1-r.Crouch*.38f;
                Play((r.Steps&1)==0?Cue.Boot:Cue.LeftBoot,.24f*gain);
                Play(Cue.Armour,.132f*gain);
            }
        }
        if(outside && !rail) Play(Cue.Grip,.38f);
        previous=r;rail=outside;progress=r.Reload;
        strokes=r.Strokes;steps=r.Steps;landings=r.Landings;previousGun=r.Gun;
        dashes=r.Dashes;slides=r.Slides;hands=r.Climbs;
        ready=r.Equipped;reloading=r.Loading;
    }
    internal void PairedAction(bool blade)=>Play(blade?Cue.Chain:Cue.Bolt,blade?.364f:.47f);
    internal void Hit()=>Play(Cue.Plate,.339f);
}
