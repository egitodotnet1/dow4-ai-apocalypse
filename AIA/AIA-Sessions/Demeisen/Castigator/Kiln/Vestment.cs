// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using Object=UnityEngine.Object;
using Visit=Demeisen.F30.Lander.Session;

namespace Demeisen.F30.Interior;

// Use the game's actual three clips and a passive transform hierarchy. A manual graph has no
// orders, physics, events or automatic clock. Only the chosen rotations reach the real skin.
internal sealed class Vestment:IDisposable
{
    readonly AnimationClip[] clips;
    readonly PlayableHandle[] tracks=new PlayableHandle[3];
    readonly GameObject stage;
    readonly Animator target;
    readonly Transform[] rotations;
    readonly Quaternion[] bind,prior;
    readonly Quaternion[] observed;
    readonly float[] amplitude=new float[3],change=new float[3],legacy=new float[3];
    readonly int[] samples=new int[3];
    readonly int[] largestAt=new int[3];
    readonly Dictionary<string,Transform> tree=new(StringComparer.Ordinal);
    PlayableGraph graph;
    PlayableHandle mix;
    bool owned,disposed,rehearsing;
    int count;
    internal int Size=>rotations.Length;

    Transform Mirror(Transform original,string path)
    {
        if(tree.TryGetValue(path,out var known))return known;
        int k=path.LastIndexOf('/');
        var parent=Mirror(original,k<0?"":path.Substring(0,k));
        var node=original.Find(path);
        if(!node)throw new InvalidDataException("Unresolved joint "+path);
        var go=new GameObject(path.Substring(k+1));
        try
        {
            go.hideFlags=HideFlags.DontSave;
            var t=go.transform;
            t.SetParent(parent,false);
            t.SetLocalPositionAndRotation(node.localPosition,node.localRotation);
            t.localScale=node.localScale;
            tree.Add(path,t);
            return t;
        }
        catch{Object.Destroy(go);throw;}
    }

    internal Vestment(Transform origin,Transform[] driven,AnimationClip idle,AnimationClip move,AnimationClip alert)
    {
        clips=new[]{idle,move,alert};
        rotations=new Transform[driven.Length];
        bind=new Quaternion[driven.Length];
        prior=new Quaternion[driven.Length];
        observed=new Quaternion[checked(clips.Length*driven.Length)];
        try
        {
            if(!origin||!origin.parent||!origin.parent.gameObject.activeInHierarchy||driven.Length!=14)
                throw new InvalidOperationException("Uncalibrated pose stage");
            stage=new GameObject("F30.NativePose");
            stage.hideFlags=HideFlags.DontSave;
            stage.SetActive(false);
            stage.transform.SetParent(origin.parent,false);
            tree.Add("",stage.transform);
            foreach(string path in Selection.Paths)Mirror(origin,path);
            for(int j=0;j<driven.Length;j++)
            {
                int found=0;
                foreach(var item in tree)
                    if(item.Value.name==driven[j].name){rotations[j]=item.Value;++found;}
                if(found!=1)throw new InvalidDataException("No unique motion path for "+driven[j].name);
                bind[j]=rotations[j].localRotation;
            }
            target=stage.AddComponent<Animator>();
            target.applyRootMotion=false;
            target.fireEvents=false;
            target.cullingMode=AnimatorCullingMode.AlwaysAnimate;
            stage.SetActive(true);
            Control();
            Restore(origin);
            Prepare();
            Probe();
        }
        catch {Dispose();throw;}
    }

    void Control()
    {
        for(int k=0;k<clips.Length;k++)
        {
            var clip=clips[k];
            if(!clip||clip.length<=0||clip.humanMotion||clip.legacy)
                throw new InvalidDataException("Expected native generic motion");
            for(int phase=0;phase<4;phase++)
            {
                clip.SampleAnimation(stage,clip.length*(phase+.35f)/4);
                for(int j=0;j<Size;j++)
                    legacy[k]=Math.Max(legacy[k],Quaternion.Angle(bind[j],rotations[j].localRotation));
            }
            Visit.NoteCrew(FormattableString.Invariant(
                $"reference={k} name={clip.name} duration={clip.length:R} sampleAngle={legacy[k]:R}"));
        }
    }

    void Restore(Transform original)
    {
        foreach(var pair in tree)
        {
            if(pair.Key.Length==0)continue;
            var source=original.Find(pair.Key);
            pair.Value.SetLocalPositionAndRotation(source.localPosition,source.localRotation);
            pair.Value.localScale=source.localScale;
        }
        stage.transform.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
        stage.transform.localScale=Vector3.one;
    }

    void Prepare()
    {
        graph=PlayableGraph.Create("F30.NativePose");
        owned=graph.IsValid();
        if(!owned)throw new InvalidOperationException("No manual clip graph");
        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        var mixer=AnimationMixerPlayable.Create(graph,clips.Length);
        mix=mixer.GetHandle();
        for(int k=0;k<clips.Length;k++)
        {
            var clip=AnimationClipPlayable.Create(graph,clips[k]);
            clip.SetApplyFootIK(false);
            tracks[k]=clip.GetHandle();
            if(!tracks[k].IsValid()||!graph.Connect(clip,0,mixer,k))
                throw new InvalidOperationException("Missing native pose input "+k);
            tracks[k].SetSpeed(0);
        }
        var output=AnimationPlayableOutput.Create(graph,"F30.Priest",target);
        var sink=output.GetHandle();
        if(!sink.IsValid()||!mix.IsValid())throw new InvalidOperationException("No manual output");
        sink.SetSourcePlayable(mix,0);
        sink.SetWeight(1);
        graph.Play();
    }

    void Evaluate(int active,double time)
    {
        for(int k=0;k<clips.Length;k++)mix.SetInputWeight(k,k==active?1:0);
        tracks[active].SetTime(time%clips[active].length);
        graph.Evaluate(0f);
        if(!target||!target.isInitialized||!stage.activeInHierarchy)
            throw new InvalidOperationException("Uninitialized pose target");
    }

    void Probe()
    {
        rehearsing=true;
        for(int k=0;k<clips.Length;++k)
        {
            float peak=0,variation=0;
            for(int i=0;i<8;i++)
            {
                Evaluate(k,clips[k].length*(i+.2)/8);
                for(int j=0;j<Size;j++)
                {
                    var q=rotations[j].localRotation;
                    if(i==0)prior[j]=q;
                    variation=Math.Max(variation,Quaternion.Angle(prior[j],q));
                    peak=Math.Max(peak,Quaternion.Angle(bind[j],q));
                }
            }
            Visit.NoteCrew(FormattableString.Invariant(
                $"playable={k} peak={peak:R} range={variation:R} direct={legacy[k]:R}"));
        }
        rehearsing=false;
    }

    internal void Read(AnimationClip clip,double seconds)
    {
        if(disposed||rehearsing||!double.IsFinite(seconds)||seconds<0)
            throw new InvalidOperationException("Invalid clip access");
        int k=clip==clips[0]?0:clip==clips[1]?1:clip==clips[2]?2:-1;
        if(k<0)throw new InvalidOperationException("Unknown clip");
        Evaluate(k,seconds);
        ++count;
        ++samples[k];
        for(int j=0;j<Size;++j)
        {
            var q=rotations[j].localRotation;
            float delta=Quaternion.Angle(q,bind[j]);
            if(!float.IsFinite(delta))throw new InvalidOperationException("Invalid sample");
            if(delta>amplitude[k]){amplitude[k]=delta;largestAt[k]=j;}
            int index=k*Size+j;
            if(samples[k]>1)change[k]=Math.Max(change[k],Quaternion.Angle(observed[index],q));
            observed[index]=q;
        }
    }

    internal Quaternion Rotation(int index)=>rotations[index].localRotation;

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        try
        {
            if(owned&&graph.IsValid())graph.Destroy();
        }
        finally
        {
            if(stage){stage.SetActive(false);Object.Destroy(stage);}
            if(count>0)
                for(int k=0;k<clips.Length;k++)
                    Visit.NoteCrew(FormattableString.Invariant(
                        $"track={k} reads={samples[k]} peak={amplitude[k]:R} sampleDelta={change[k]:R} joint={largestAt[k]}"));
            tree.Clear();
        }
    }
}
