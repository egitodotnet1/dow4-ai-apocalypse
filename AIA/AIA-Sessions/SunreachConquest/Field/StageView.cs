using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using FlatPass=KingArt.Rendering.Outline.Flat.FlatOutlinePass;
using Obj=UnityEngine.Object;

namespace Princeps.Ground;

internal sealed partial class Display
{
    internal void PrepareField()
    {
        if(!artReady||!insignia||ribbon)return;
        // Lay out both views while the parent canvases are disabled. The
        // first Tab press only needs fresh positions and ownership values.
        if(root.activeSelf)throw new InvalidOperationException("Field view already visible");
        Resize();
        ActivateInfantry(true);
        MakeRibbon();
        RibbonShape();
        ribbon.SetActive(false);
        long at=Stopwatch.GetTimestamp();
        if(!command)OpenCanvas();
        if(!table)MakeTable();
        LayoutTable();
        SwitchMap(false);
        if(command.activeSelf||table.activeSelf||root.activeSelf)
            throw new InvalidOperationException("Unexpected visible map during staging");
        Record.Event("mapReady",$"ms={(Stopwatch.GetTimestamp()-at)*1000.0/Stopwatch.Frequency:f2} w={width} h={height}");
    }
}

// Hold only references found during this match. Read each enabled state
// at takeover and give it back on release. A replaced camera, missing
// volume or stale slot uses the stock lookup instead.
internal sealed class Passes
{
    readonly Camera owner;
    readonly FlatPass flat;
    readonly CustomPassVolume flatOwner,ground;
    readonly int flatSlot;
    readonly int names;

    internal Passes(Camera camera,double hud)
    {
        owner=camera;
        var before=Stopwatch.GetTimestamp();
        double Millis()=>(Stopwatch.GetTimestamp()-before)*1000.0/Stopwatch.Frequency;
        flat=FlatPass.Instance;
        double silhouette=Millis();
        foreach(var volume in Obj.FindObjectsOfType<CustomPassVolume>())
        {
            if(!volume||!volume.isActiveAndEnabled||volume.customPasses==null)continue;
            if(IsGround(volume)){ground=volume;names++;}
            for(int j=0;flat!=null&&j<volume.customPasses.Count;j++)
            {
                var pass=volume.customPasses[j];
                if(pass!=null&&pass.Pointer==flat.Pointer)
                {
                    flatOwner=volume;flatSlot=j;
                    break;
                }
            }
        }
        Record.Event("preflight",$"hudMs={hud:f2} flatMs={silhouette:f2} groundMs={Millis()-silhouette:f2} anchored={flatOwner!=null} groups={names}");
    }

    static bool IsGround(CustomPassVolume v)=>v&&v.isActiveAndEnabled&&v.gameObject.name=="OutlineGroundVolume"&&
        v.injectionPoint==CustomPassInjectionPoint.BeforePostProcess&&v.customPasses!=null;

    internal static FlatPass Silhouette(Passes set,Camera camera)
    {
        if(set!=null&&set.owner==camera&&set.flatOwner&&set.flatOwner.isActiveAndEnabled)
        {
            var list=set.flatOwner.customPasses;
            if(list!=null&&list.Count>set.flatSlot&&list[set.flatSlot]?.Pointer==set.flat.Pointer)
                return set.flat;
        }
        return FlatPass.Instance;
    }

    internal static IEnumerable<CustomPassVolume> Terrain(Passes set,Camera camera)
    {
        if(set!=null&&set.owner==camera&&set.names==1&&IsGround(set.ground))
        {
            yield return set.ground;
            yield break;
        }
        foreach(var volume in Obj.FindObjectsOfType<CustomPassVolume>())yield return volume;
    }
}

internal sealed partial class Session
{
    Passes matchPasses;
    void PrepareFieldView(Camera camera)
    {
        try{matchPasses=new Passes(camera,hudPreparation);}
        catch(Exception e){Record.Event("preflight","Outline read deferred "+e.GetType().Name);}
    }
}
