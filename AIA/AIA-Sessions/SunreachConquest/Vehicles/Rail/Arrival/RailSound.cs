using System;
using System.IO;
using UnityEngine;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using N=System.Numerics;
using U=UnityEngine.Object;

namespace Princeps.Transit;

// No global DSP settings, listener changes, automatic gain, secondary clock
// or coroutines. The host keeps the footfalls and owns the observer.
public sealed class RailSound : IDisposable
{
    public const string Key=RailRooms.Key;
    readonly RailArrival mix=new();
    readonly AudioClip[] clips=new AudioClip[7];
    readonly AudioSource[] voices=new AudioSource[RailArrival.Count];
    readonly AudioLowPassFilter[] filters=new AudioLowPassFilter[RailArrival.Count];
    readonly int[] instance=new int[RailArrival.Count];
    readonly GameObject node;
    bool disposed,paused;
    public int Starts {get;private set;}
    public int Reports {get;private set;}

    void Read(int index,float[] samples)
    {
        int width=RailRooms.Width(index);
        string label=index switch {5=>"valley",6=>"bulkhead",_=>((ReportClip)index).ToString()};
        var clip=clips[index]=AudioClip.Create("Castigator "+label,samples.Length/width,width,RailPCM.Rate,false);
        var pcm=(Il2CppStructArray<float>)samples;
        if(!clip||!clip.SetData(pcm,0))throw new InvalidDataException("Rail sound upload");
        clip.hideFlags=HideFlags.HideAndDontSave;
    }

    public RailSound(Transform parent,Func<string,Stream> load)
        :this(parent,RailRooms.Prepare(load)){}
    public RailSound(Transform parent,RailRooms bank)
    {
        if(!parent)throw new ArgumentException("Sound parent");
        ArgumentNullException.ThrowIfNull(bank);
        try
        {
            for(int index=0;index<clips.Length;index++)Read(index,bank.Clips[index]);
            node=new GameObject("Castigator pressure");
            node.hideFlags=HideFlags.HideAndDontSave;
            node.SetActive(false);
            node.transform.SetParent(parent,false);
            for(int i=0;i<voices.Length;i++)
            {
                var spot=new GameObject("Rail emitter "+i);
                spot.hideFlags=HideFlags.HideAndDontSave;
                spot.transform.SetParent(node.transform,false);
                var output=voices[i]=spot.AddComponent<AudioSource>();
                output.playOnAwake=false;
                output.loop=false;
                output.spatialBlend=0;
                output.dopplerLevel=0;
                output.volume=0;
                output.priority=i==0?115:i>=4?109:83;
                output.reverbZoneMix=0;
                var cut=filters[i]=spot.AddComponent<AudioLowPassFilter>();
                cut.lowpassResonanceQ=.706f;
                cut.cutoffFrequency=17600;
            }
            node.SetActive(true);
        }
        catch {Dispose();throw;}
    }

    void Stop(int i)
    {
        if(instance[i]==0)return;
        if(voices[i])voices[i].Stop();
        instance[i]=0;
    }

    public void Clear()
    {
        mix.Clear();
        paused=false;
        for(int i=0;i<voices.Length;i++)Stop(i);
    }

    public void Mix(RailWitness witness,N.Quaternion gaze,float sky,float volume,bool pause=false)
    {
        if(disposed)return;
        if(witness==null||!node||!node.activeInHierarchy||!witness.Active&&witness.Charge<=0)
        {
            Clear();
            return;
        }
        try
        {
            mix.Resolve(witness,gaze,sky,volume);
            for(int i=0;i<voices.Length;i++)
            {
                ref readonly var next=ref mix.Voices[i];
                if(next.Instance==0){Stop(i);continue;}
                var source=voices[i];
                if(pause)
                {
                    if(!paused&&instance[i]!=0)source.Pause();
                    continue;
                }
                source.volume=next.Volume;
                source.panStereo=next.Pan;
                filters[i].cutoffFrequency=next.Hz;
                if(instance[i]==next.Instance)
                {
                    if(paused)source.UnPause();
                    continue;
                }
                Stop(i);
                source.clip=clips[(int)next.Clip];
                // When an impulse is crossed mid-frame keep its transient.
                // A late authorized observer instead joins at the actual age.
                source.timeSamples=next.Start;
                source.Play();
                instance[i]=next.Instance;
                Starts++;
                if(i==1)Reports++;
            }
            paused=pause;
        }
        catch {Clear();throw;}
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        Clear();
        if(node){node.SetActive(false);U.Destroy(node);}
        foreach(var c in clips)if(c)U.Destroy(c);
    }
}
