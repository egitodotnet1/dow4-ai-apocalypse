using System;
using System.IO;
using UnityEngine;
using Princeps.Transit;
using Princeps.Sunreach;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Object=UnityEngine.Object;
using N=System.Numerics;

namespace Princeps.Ground;

// Five local voice slots at most. Each clip finishes before the next normal
// event of the same type. Existing deck channels keep the structure-borne mix.
internal sealed class FieldSound:IDisposable
{
    readonly GroundEar ear=new();
    readonly AudioSource[] sources=new AudioSource[5];
    readonly AudioClip[] clips=new AudioClip[5];
    readonly GameObject node;
    bool paused,aboard;
    int steps,rush,tremor;

    internal FieldSound(Transform root,GroundVoices table)
    {
        try
        {
            node=new GameObject("Castigator field sound");
            node.hideFlags=HideFlags.HideAndDontSave;
            node.SetActive(false);
            node.transform.SetParent(root,false);
            for(int k=0;k<clips.Length;k++)
            {
                var pcm=table.Clips[k];
                var clip=clips[k]=AudioClip.Create("Caldera "+k,pcm.Length,1,GroundVoices.Rate,false);
                if(!clip||!clip.SetData((Il2CppStructArray<float>)pcm,0))throw new InvalidDataException("Valley "+k);
                clip.hideFlags=HideFlags.HideAndDontSave;
                var voice=sources[k]=node.AddComponent<AudioSource>();
                voice.playOnAwake=false;
                voice.clip=clip;
                voice.spatialBlend=0;
                voice.dopplerLevel=0;
                voice.loop=false;
                voice.reverbZoneMix=0;
                voice.priority=k<3?157:110;
                voice.volume=0;
            }
            node.SetActive(true);
        }
        catch{Dispose();throw;}
    }
    void Stop()
    {
        foreach(var s in sources)if(s)s.Stop();
        paused=false;
    }
    internal void Clear(){ear.Clear();Stop();}
    internal void Pause()
    {
        if(paused)return;
        foreach(var voice in sources)if(voice)voice.Pause();
        paused=true;
    }
    internal void Present(District city,RailWitness w,N.Vector3 eye,N.Quaternion rotation,float sky,bool onDeck)
    {
        if(!node||!node.activeInHierarchy){Clear();return;}
        if(aboard!=onDeck)
        {
            aboard=onDeck;
            if(onDeck)for(int k=0;k<3;k++)sources[k].Stop();
        }
        ear.Step(city.Route,city.Clock,w,eye,rotation,sky,onDeck);
        if(ear.Reset)Stop();
        if(paused)
        {
            foreach(var voice in sources)voice.UnPause();
            paused=false;
        }
        for(int i=0;i<ear.Count;i++)
        {
            var cue=ear.Read(i);
            var voice=sources[cue.Clip];
            if(cue.Gain<=.001f)continue;
            voice.volume=cue.Gain;
            voice.panStereo=cue.Pan;
            voice.Play();
            if(cue.Clip==GroundVoices.Soil)tremor++;
            else if(cue.Clip==GroundVoices.Sand)rush++;
            else if(cue.Clip<2)steps++;
        }
    }
    public void Dispose()
    {
        Record.Event("valley",$"steps={steps} ground={tremor} front={rush} over={ear.Overruns}");
        if(node){node.SetActive(false);Object.Destroy(node);}
        foreach(var clip in clips)if(clip)Object.Destroy(clip);
    }
}
