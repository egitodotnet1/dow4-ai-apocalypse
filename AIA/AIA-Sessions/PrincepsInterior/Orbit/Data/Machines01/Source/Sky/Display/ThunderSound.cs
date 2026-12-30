using System;
using System.IO;
using UnityEngine;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using N=System.Numerics;
using U=UnityEngine.Object;

namespace Princeps.Transit;

// Local observer only. Reuse the existing running turbine, wind and two
// cannon sounds. This instance owns the three supplemental clips only.
public sealed class ThunderSound : IDisposable
{
    public const string Key="Thunder.sfx";
    readonly ThunderMix mixer=new();
    readonly GameObject node;
    readonly AudioClip[] clips=new AudioClip[7];
    readonly AudioSource[] voices=new AudioSource[ThunderMix.Capacity];
    readonly AudioLowPassFilter[] filters=new AudioLowPassFilter[ThunderMix.Capacity];
    readonly int[] previous=new int[ThunderMix.Capacity];
    readonly int[] playing=new int[ThunderMix.Capacity];
    bool disposed,paused,quiet=true;
    public int Reports=>mixer.Reports;
    public int Passes=>mixer.Crossings;
    public int Dropped=>mixer.Capped;

    void Upload(int i,float[] data)
    {
        var c=clips[i]=AudioClip.Create("Interceptor "+(JetClip)i,data.Length,1,ThunderBank.Rate,false);
        if(!c||!c.SetData((Il2CppStructArray<float>)data,0))
            throw new InvalidDataException("Fighter sound upload");
        c.hideFlags=HideFlags.HideAndDontSave;
    }

    public ThunderSound(Transform parent,SoundBank bank,Func<string,Stream> load)
    {
        if(!parent)throw new ArgumentException("Fighter sound parent");
        ArgumentNullException.ThrowIfNull(bank);
        ArgumentNullException.ThrowIfNull(load);
        try
        {
            clips[3]=bank[Cue.Thrust];clips[4]=bank[Cue.Stream];
            clips[5]=bank[Cue.BolterA];clips[6]=bank[Cue.BolterB];
            for(int i=3;i<clips.Length;i++)
                if(!clips[i])throw new InvalidDataException("Expired vehicle sound");
            using var file=load(Key);
            ThunderBank.Read(file,Upload);
            node=new GameObject("Guard overflight");
            node.hideFlags=HideFlags.HideAndDontSave;
            node.SetActive(false);
            node.transform.SetParent(parent,false);
            for(int i=0;i<voices.Length;i++)
            {
                var child=new GameObject("Fighter source "+i);
                child.hideFlags=HideFlags.HideAndDontSave;
                child.transform.SetParent(node.transform,false);
                var source=voices[i]=child.AddComponent<AudioSource>();
                source.playOnAwake=false;
                source.loop=i<2;
                source.spatialBlend=source.dopplerLevel=source.reverbZoneMix=source.volume=0;
                source.priority=i<2?157:107;
                var filter=filters[i]=child.AddComponent<AudioLowPassFilter>();
                filter.lowpassResonanceQ=1;
                filter.cutoffFrequency=17500;
            }
            node.SetActive(true);
        }
        catch { Dispose();throw; }
    }

    public void Fire(in Discharge shot,Signs allowed)
    {
        if(disposed||paused||!node||!node.activeInHierarchy)return;
        mixer.Fire(shot,allowed);
        quiet=false;
    }
    void Stop(int i)
    {
        if(playing[i]!=0&&voices[i])voices[i].Stop();
        playing[i]=0;
    }

    public void Clear()
    {
        if(quiet)return;
        mixer.Clear();
        for(int i=0;i<voices.Length;i++){Stop(i);previous[i]=0;}
        quiet=true;
        paused=false;
    }

    public void Tick(float dt,Aircraft pose,bool audible,N.Vector3 ear,N.Quaternion gaze,float sky,float volume,bool pause=false)
    {
        if(disposed)return;
        if(!node||!node.activeInHierarchy||!audible||!clips[3])
        {
            Clear();
            return;
        }
        try
        {
            quiet=false;
            if(pause||dt==0)
            {
                if(!paused)
                    for(int i=0;i<voices.Length;i++)if(playing[i]!=0)voices[i].Pause();
                paused=true;
                return;
            }
            mixer.Tick(dt,pose,true,ear,gaze,sky,volume);
            for(int i=0;i<voices.Length;i++)
            {
                ref readonly var ch=ref mixer.Output[i];
                var s=voices[i];
                if(ch.Instance==0||!clips[(int)ch.Key]){Stop(i);continue;}
                bool start=playing[i]!=ch.Instance;
                if(start)
                {
                    Stop(i);
                    if(i>=2&&previous[i]==ch.Instance)continue;
                    s.clip=clips[(int)ch.Key];
                }
                s.volume=ch.Level;
                s.panStereo=ch.Pan;
                s.pitch=ch.Pitch;
                filters[i].cutoffFrequency=ch.Filter;
                if(start)
                {
                    s.Play();
                    playing[i]=previous[i]=ch.Instance;
                }
                else if(paused)s.UnPause();
            }
            paused=false;
        }
        catch {Clear();throw;}
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        Clear();
        if(node){node.SetActive(false);U.Destroy(node);}
        for(int i=0;i<3;i++)if(clips[i])U.Destroy(clips[i]);
    }
}
