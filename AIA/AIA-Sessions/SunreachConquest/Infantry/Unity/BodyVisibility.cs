using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Princeps.Ground;

internal sealed partial class Control
{
    // DW4 can replace both the skinned mesh and weapon as it optimises a new
    // recruit. Track only the renderers under that specific puppet. Leave its
    // animation running and its own LOD/visibility controller fully in charge.
    sealed class LayerEntry
    {
        internal readonly Renderer Surface;
        internal ShadowCastingMode Cast;
        internal readonly int Instance;
        internal readonly string Label;
        internal int Seen,Began;
        internal LayerEntry(Renderer part)
        {
            Surface=part;
            Cast=part.shadowCastingMode;
            Label=part.name;
            Instance=part.GetInstanceID();
        }
    }

    readonly List<LayerEntry> hidden=new(8);
    bool keepCovered;
    int masks,replaced,redrawn,coveredFrames,uncovered,restored,restoreErrors,inherited;
    Transform maskOwner;

    void Conceal()
    {
        keepCovered=true;
        CoverNative();
    }
    void Uncover(int index)
    {
        var state=hidden[index];
        hidden.RemoveAt(index);
        try
        {
            var r=state.Surface;
            if(r && r.shadowCastingMode==ShadowCastingMode.ShadowsOnly)
            {
                r.shadowCastingMode=state.Cast;
                if(Record.Inspect)
                {
                    if(r.shadowCastingMode==state.Cast)++restored;
                    else ++restoreErrors;
                }
            }
        }
        catch(Exception e){Record.Fault("restore native body",e);}
    }
    void DropMask()
    {
        for(int i=hidden.Count-1;i>=0;i--)Uncover(i);
        maskOwner=null;
    }
    internal void CoverNative()
    {
        if(!Bound || Mounted || member<0 || !hasSuit && !keepCovered)return;
        var system=KingArt.BattleLib.Battle.PuppetSystem?.TryCast<Assets.Code.Gameplay.RunAndGunSystem>();
        if(system==null || !system._entityIdToVisualPuppet.TryGetValue(member,out var puppet) ||
           puppet==null || puppet.EntityId!=member || puppet.UnitEntityId!=Id || puppet._model==null)
        {
            DropMask();
            return;
        }
        var root=puppet._model.transform;
        if(!root) {DropMask();return;}
        if(!maskOwner || maskOwner.Pointer!=root.Pointer)
        {
            DropMask();
            maskOwner=root;
        }
        ++coveredFrames;
        foreach(var part in root.GetComponentsInChildren<Renderer>(true))
        {
            if(!part)continue;
            LayerEntry state=null;
            int instance=part.GetInstanceID();
            for(int i=0;i<hidden.Count;i++)
                if(hidden[i].Instance==instance && hidden[i].Surface)
                {state=hidden[i];break;}
            if(state==null)
            {
                state=new LayerEntry(part){Began=coveredFrames};
                hidden.Add(state);
                ++masks;
                if(coveredFrames>1)++replaced;
                if(Record.Inspect && masks<=18)
                    Record.Event("covered",$"member={member} frame={coveredFrames} name={part.name} object={state.Instance} kind={(part.TryCast<SkinnedMeshRenderer>()!=null?"skin":"attached")} cast={state.Cast} off={part.forceRenderingOff} enabled={part.enabled} active={part.gameObject.activeInHierarchy}");
            }
            else if(part.shadowCastingMode!=ShadowCastingMode.ShadowsOnly)++redrawn;
            state.Seen=coveredFrames;
            // forceRenderingOff is also used by the game's pool. A shadows-only
            // override permits native culling updates while excluding duplicate
            // armour and weapons from the colour and depth passes.
            if(part.shadowCastingMode!=ShadowCastingMode.ShadowsOnly)
                part.shadowCastingMode=ShadowCastingMode.ShadowsOnly;
            if(Record.Inspect && part.enabled && part.gameObject.activeInHierarchy &&
                !part.forceRenderingOff && part.shadowCastingMode!=ShadowCastingMode.ShadowsOnly)++uncovered;
        }
        for(int i=hidden.Count-1;i>=0;--i)
        {
            var old=hidden[i];
            if(old.Seen==coveredFrames)continue;
            // The optimiser can clone a masked skin and destroy the donor on
            // the same frame. Restore the clone to that donor's pre-view mode.
            if(old.Label.StartsWith("ModKit infantry ",StringComparison.Ordinal) &&
               old.Cast!=ShadowCastingMode.ShadowsOnly && old.Seen==coveredFrames-1)
            {
                foreach(var fresh in hidden)
                {
                    if(fresh.Began!=coveredFrames || fresh.Label!=old.Label ||
                       fresh.Cast!=ShadowCastingMode.ShadowsOnly)continue;
                    fresh.Cast=old.Cast;
                    ++inherited;
                    break;
                }
            }
            Uncover(i);
        }
    }
    void RestoreMask()
    {
        keepCovered=false;
        DropMask();
        if(coveredFrames>0)Record.Event("maskEnd",$"member={member} frames={coveredFrames} parts={masks} new={replaced} resets={redrawn} leaks={uncovered} inherited={inherited} restored={restored} errors={restoreErrors}");
        masks=replaced=redrawn=coveredFrames=uncovered=restored=restoreErrors=inherited=0;
    }
}
