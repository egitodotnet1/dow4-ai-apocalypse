using System;
using UnityEngine;
using U=UnityEngine.Object;
using N=System.Numerics;
using static System.MathF;

namespace Princeps.Transit;

// Reuse the single game listener. Only passive children of the private visual root
// are created. The fixed pool also bounds long cannon tails under low frame rates.
public sealed class MachineAudio : IDisposable
{
    readonly SoundBank bank;
    readonly VehicleMix mix;
    readonly GameObject host;
    readonly AudioSource[] engine=new AudioSource[4],voice=new AudioSource[8];
    readonly AudioLowPassFilter[] filters=new AudioLowPassFilter[9];
    readonly bool[] running=new bool[4];
    readonly Transform[] anchors=new Transform[8];
    readonly float[] life=new float[8],level=new float[8];
    bool disposed,paused,hidden;
    float filter;
    Cue line;
    public float Level {get; set;} = 1;
    public int Suspensions {get; private set;}
    public int Resumed {get; private set;}
    public int Played {get; private set;}
    public int Filtered {get; private set;}
    public int Dropped {get; private set;}

    static Vector3 Point(N.Vector3 v) => new(v.X,v.Y,v.Z);

    static AudioSource Speaker(GameObject node,int priority)
    {
        var s=node.AddComponent<AudioSource>();
        s.playOnAwake=false;
        s.dopplerLevel=0;
        s.volume=0;
        s.spatialBlend=1;
        s.priority=priority;
        s.rolloffMode=AudioRolloffMode.Linear;
        // Distance is applied once in VehicleMix. Preserve Unity's panning.
        s.minDistance=750;
        s.maxDistance=800;
        s.reverbZoneMix=.11f;
        return s;
    }

    static GameObject Node(Transform parent,string name)
    {
        var go=new GameObject(name);
        go.hideFlags=HideFlags.DontSave;
        go.transform.SetParent(parent,false);
        return go;
    }

    public MachineAudio(SoundBank bank,Transform localRoot,Machine type)
    {
        ArgumentNullException.ThrowIfNull(bank);
        if (!localRoot) throw new ArgumentException("Missing private vehicle",nameof(localRoot));
        this.bank=bank;
        mix=new VehicleMix(type);
        try
        {
            host=Node(localRoot,"Transit "+type+" sound");
            host.SetActive(false);
            for (int i=0;i<engine.Length;i++)
            {
                AudioSource s=engine[i]=Speaker(host,146+i);
                s.loop=true;
                s.clip=bank[mix.Loop[i].Key];
                if (!s.clip) throw new InvalidOperationException("Vehicle sound bank unloaded");
            }
            // Do not add or change any listener or global DSP object.
            filters[0]=host.AddComponent<AudioLowPassFilter>();
            for (int i=0;i<voice.Length;i++)
            {
                var g=Node(host.transform,"Transit event "+i);
                anchors[i]=g.transform;
                voice[i]=Speaker(g,i<4 ? 103 : 128);
                filters[i+1]=g.AddComponent<AudioLowPassFilter>();
            }
            host.SetActive(true);
        }
        catch { Dispose(); throw; }
    }

    // Visibility and simulation pause have different lifetimes. The parent
    // may go inactive before Pause(true) on a tank or between two regular
    // ticks on a ferry. Never queue an effect for a hidden source.
    bool Available()
    {
        if(disposed || !host) return false;
        if(!host.activeInHierarchy)
        {
            if(!hidden)
            {
                hidden=true;
                Suspensions++;
                mix.Hidden();
                Array.Clear(running,0,running.Length);
                Array.Clear(life,0,life.Length);
            }
            return false;
        }
        if(hidden)
        {
            hidden=false;
            Resumed++;
            foreach(var s in voice) s.Stop();
            foreach(var s in engine) s.Stop();
        }
        return true;
    }

    public void Tick(float dt,in VehicleSound state)
    {
        if (!Available() || paused || !(dt>0) || !float.IsFinite(dt)) return;
        dt=Min(dt,.12f);
        mix.Tick(dt,state);
        if (mix.Initialized) host.transform.position=Point(state.Centre);
        float volume=Math.Clamp(Steering.Safe(Level),0,1);
        for (int i=0;i<engine.Length;i++)
        {
            var ch=mix.Loop[i];
            var s=engine[i];
            float gain=ch.Gain*volume;
            if (gain<(running[i] ? .0012f : .003f) || !mix.Initialized)
            {
                if (running[i]) {s.Stop();running[i]=false;}
                continue;
            }
            s.volume=gain;
            s.pitch=ch.Pitch;
            s.spatialBlend=mix.Spatial;
            if (!running[i]) {s.Play();running[i]=true;}
        }
        for (int i=0;i<life.Length;i++)
        {
            if (life[i]<=0) continue;
            if (i==7 && !mix.Audible(line))
            {
                voice[i].Stop();
                life[i]=0;
                continue;
            }
            life[i]=Max(0,life[i]-dt);
            voice[i].volume=level[i]*volume;
            voice[i].spatialBlend=mix.Spatial;
        }
        if (Abs(filter-mix.Cutoff)>100 && mix.Initialized)
        {
            filter=mix.Cutoff;
            foreach (var f in filters)
            {
                if (!f) continue;
                f.cutoffFrequency=filter;
                f.enabled=filter<18850;
            }
            Filtered++;
        }
        for (int i=0;i<mix.Count;i++) Play(mix.Events[i]);
    }

    public void Fire(Discharge shot)
    {
        if(Available()&&!paused) Play(mix.Shot(shot));
    }

    public void Hit(float weight)
    {
        if(Available()&&!paused) Play(mix.Hit(weight));
    }

    void Play(in Effect sound)
    {
        if (disposed || paused || !host || sound.Gain<.005f) return;
        int first=sound.Key>=Cue.RadioA ? 7 : sound.Key>=Cue.LaserA && sound.Key<=Cue.BolterB ? 0 : 4;
        int limit=first==7 ? 8 : first==0 ? 4 : 7;
        int k=first;
        for (int i=first;i<limit;i++) if (life[i]<life[k]) k=i;
        if (life[k]>.12f && level[k]>sound.Gain*1.4f) { Dropped++;return; }
        var clip=bank[sound.Key];
        if (!clip) return;
        var s=voice[k];
        if (k==7) line=sound.Key;
        anchors[k].position=Point(sound.At);
        s.Stop();
        s.clip=clip;
        s.pitch=sound.Pitch;
        s.spatialBlend=mix.Spatial;
        level[k]=sound.Gain;
        s.volume=sound.Gain*Math.Clamp(Steering.Safe(Level),0,1);
        life[k]=clip.length/sound.Pitch;
        s.Play();
        Played++;
    }

    public void Pause(bool hold)
    {
        if(!Available()){paused=hold;return;}
        if(paused==hold)return;
        paused=hold;
        if (hold && life[7]>0) { voice[7].Stop();life[7]=0; }
        for(int i=0;i<engine.Length;i++)
        {
            if(!running[i])continue;
            var s=engine[i];
            if(hold) s.Pause();
            else
            {
                s.UnPause();
                // A full hide/show pair during an existing pause does not
                // always reach Tick. UnPause cannot restart a stopped loop.
                if(!s.isPlaying) running[i]=false;
            }
        }
        foreach (var s in voice) { if (hold) s.Pause(); else s.UnPause(); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed=true;
        if(host && host.activeInHierarchy)
        {
            foreach (var s in engine) if (s) s.Stop();
            foreach (var s in voice) if (s) s.Stop();
        }
        if (host) { host.SetActive(false); U.Destroy(host); }
    }
}
