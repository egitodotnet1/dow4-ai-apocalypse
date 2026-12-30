using System;
using System.Collections.Generic;
using KingArt.GameCore;
using KingArt.Input.Services;
using KingArt.RTSCamera.Public;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Obj=UnityEngine.Object;
using Princeps.Field;
using UnityEngine;
using UnityEngine.InputSystem;
using Action=System.Action;

namespace Princeps.Ground;

// Record only what this pilot owns. No changes to time scale, selection, game settings or camera profiles.
internal sealed partial class Lease:IDisposable
{
    readonly Stack<Action> undo=new();
    readonly List<Canvas> hiddenHud=new();
    readonly Action verify;
    readonly bool captureMouse;
    internal bool Restored {get;private set;}
    internal int OriginalActions {get;private set;}
    internal readonly Camera Camera;
    readonly Transform mount;
    bool released;
    readonly Passes matchPasses;
    internal Lease(Camera camera,int layer,bool captureCursor=true,Passes initial=null,HandoverClock trace=null)
    {
        Camera=camera;
        matchPasses=initial;
        captureMouse=captureCursor && !Record.Inspect;
        mount=camera.transform;
        var position=mount.position;
        var rotation=mount.rotation;
        float fov=camera.fieldOfView,near=camera.nearClipPlane;
        bool occlusion=camera.useOcclusionCulling;
        int mask=camera.cullingMask;
        var mode=Cursor.lockState;
        bool visible=Cursor.visible;
        try
        {
            var manager=ServiceLocator.GetService<ICameraManager>();
            var rts=manager.RTSCamera;
            bool current=rts._inputEnabled;
            bool enabled=rts.LogicEnabled;
            undo.Push(()=>{ if(rts) { if(enabled) rts.EnableLogic(); rts.SetInputEnabled(current); } });
            rts.SetInputEnabled(false);
            if(enabled) rts.DisableLogic();
            var service=ServiceLocator.GetService<IInputService>();
            if(service==null) throw new InvalidOperationException("No battle input");
            var asset=service.InputActionAsset;
            if(!asset) throw new InvalidOperationException("No action maps");
            trace?.Mark("services");var actions=new List<InputAction>();
            var maps=asset.actionMaps;
            for(int i=0;i<maps.Count;i++)
            {
                var group=maps[i].actions;
                for(int j=0;j<group.Count;j++) if(group[j].enabled) actions.Add(group[j]);
            }
            var handoff=new CommandReturn(asset,actions);
            captureHandoff=handoff.Capture;
            verify=()=>
            {
                int restored=0,live=0,back=0,remaining=0;
                foreach(var a in actions) if(a.enabled) restored++;
                for(int i=0;i<maps.Count;i++)
                {
                    var group=maps[i].actions;
                    for(int j=0;j<group.Count;j++) if(group[j].enabled) live++;
                }
                foreach(var canvas in hiddenHud)
                    if(canvas) { remaining++;if(canvas.enabled) back++; }
                bool view=Camera && mount && (mount.position-position).sqrMagnitude<1e-5f &&
                    Math.Abs(Quaternion.Dot(mount.rotation,rotation))>.99999f &&
                    Math.Abs(Camera.fieldOfView-fov)<.001f && Math.Abs(Camera.nearClipPlane-near)<.0001f &&
                    Camera.useOcclusionCulling==occlusion && Camera.cullingMask==mask;
                bool controls=rts && rts.LogicEnabled==enabled && rts._inputEnabled==current;
                bool cursor=Cursor.visible==visible && Cursor.lockState==mode;
                bool input=restored==actions.Count && live==restored;
                bool hud=remaining>0 && back==remaining && remaining==hiddenHud.Count;
                OriginalActions=actions.Count;
                ExactInputs=input;
                Restored=handoff.Unchanged(actions.Count,restored,live) && hud && view && controls && cursor;
                Record.Event("readback",$"actions={restored}/{actions.Count} active={live} exact={input} hud={back}/{hiddenHud.Count} visible={hud} camera={view} controls={controls} cursor={cursor}");
            };
            undo.Push(()=>{ foreach(var a in actions) if(!a.enabled) a.Enable(); });
            trace?.Mark("lookup");SuspendCommands(actions);trace?.Mark("inputs");
            Record.Event("input",$"saved={actions.Count} maps={maps.Count} rts={current} camera={enabled}");
            undo.Push(()=>{ if(Camera && mount)
            {
                mount.SetPositionAndRotation(position,rotation);
                Camera.fieldOfView=fov;
                Camera.nearClipPlane=near;
                Camera.useOcclusionCulling=occlusion;
                if(layer>=8 && layer<=29) Camera.cullingMask=mask;
            }});
            if(layer>=8 && layer<=29)
            {
                camera.cullingMask=mask|(1<<layer);
                Record.Event("equipmentView",$"game={mask:X8} own={camera.cullingMask:X8} layer={layer}");
            }
            camera.nearClipPlane=.035f;
            camera.useOcclusionCulling=false;
            if(captureMouse)
            {
                undo.Push(()=>{ Cursor.lockState=mode; Cursor.visible=visible; });
                BlankPointer();
                Cursor.lockState=CursorLockMode.Locked;
                Cursor.visible=false;
            }
            trace?.Mark("lens");HideHud();trace?.Mark("hud");
            HideSilhouettes();
            trace?.Mark("outline");TacticalMarkers();trace?.Mark("markers");
            Focus();
            trace?.Mark("focus");Protect();trace?.Mark("protection");
            GroundSnow();
        }
        catch { Dispose(); throw; }
    }


    // Keep the private equipment on a separate, unused layer for the duration of the view.
    internal static int EmptyLayer(Camera camera)
    {
        int candidates=0;
        for(int i=8;i<=29;i++)
            if(string.IsNullOrEmpty(LayerMask.LayerToName(i))) candidates|=1<<i;
        if(candidates!=0)
            foreach(var part in Obj.FindObjectsOfType<Renderer>(true))
                if(part) candidates&=~(1<<part.gameObject.layer);
        int mask=camera.cullingMask;
        int result=-1;
        for(int i=29;i>=8;i--)
            if((mask & candidates & (1<<i))!=0) { result=i;break; }
        // On Northern Fortress the default camera excludes every unnamed layer.
        // A bit has to be unnamed and free even of inactive renderers to be considered.
        if(result<0)
            for(int i=29;i>=8;i--)
                if((candidates&(1<<i))!=0) { result=i;break; }
        Record.Event("lensLayer",$"unused={candidates:X8} camera={mask:X8} layer={result}");
        return result;
    }

    HDAdditionalCameraData perspective;
    int observations;
    // A projected terrain decal even paints HDRP/Lit surfaces which decline decals in this player.
    // Only the active first-person camera changes. The actual projectors, fog, exposure and light
    // settings remain untouched. Restore the entire camera mask on every way out, including faults.
    void Protect()
    {
        var data=Camera.GetComponent<HDAdditionalCameraData>();
        if(!data) { Record.Event("decals","no local camera data"); return; }
        var previous=data.m_RenderingPathCustomFrameSettings;
        var mask=data.renderingPathCustomFrameSettingsOverrideMask;
        bool custom=data.customRenderingSettings;
        var requested=previous;
        var changed=custom?mask:default;
        requested.SetEnabled(FrameSettingsField.Decals,false);
        changed.mask[(uint)FrameSettingsField.Decals]=true;
        undo.Push(()=>
        {
            if(!data)return;
            data.m_RenderingPathCustomFrameSettings=previous;
            data.renderingPathCustomFrameSettingsOverrideMask=mask;
            data.customRenderingSettings=custom;
            bool restored=data.customRenderingSettings==custom &&
                 data.m_RenderingPathCustomFrameSettings.Equals(previous) &&
                 data.renderingPathCustomFrameSettingsOverrideMask.mask.Equals(mask.mask);
            Record.Event("decals",$"restored={restored} previous={custom}");
            if(!restored)throw new InvalidOperationException("Camera settings could not be restored");
        });
        data.m_RenderingPathCustomFrameSettings=requested;
        data.renderingPathCustomFrameSettingsOverrideMask=changed;
        data.customRenderingSettings=true;
        perspective=data;
        Record.Event("decals",$"scoped=True active={Shielded()} previous={custom}");
    }
    bool Shielded()=>perspective && perspective.customRenderingSettings &&
        perspective.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.Decals] &&
        !perspective.m_RenderingPathCustomFrameSettings.IsEnabled(FrameSettingsField.Decals);
    static bool examined;
    internal void ObserveCamera(bool captured=false)
    {
        if(!Record.Inspect || released || !perspective || observations>=3 || observations>0 && !captured)return;
        try
        {
            Record.Event("lensAudit",$"sample={observations++} captured={captured} mask={Camera.cullingMask:X8} scoped={Shielded()}");
            if(examined)return;
            examined=true;
            var asset=GraphicsSettings.currentRenderPipeline?.TryCast<HDRenderPipelineAsset>();
            if(asset==null)return;
            var settings=asset.currentPlatformRenderPipelineSettings;
            Record.Event("projectorLayers",$"decals={settings.supportDecals} selective={settings.supportDecalLayers} lights={settings.supportLightLayers}");
            var groups=new Dictionary<string,int>();
            foreach(var p in Obj.FindObjectsOfType<DecalProjector>())
            {
                if(!p || !p.isActiveAndEnabled)continue;
                string key=p.decalLayerMask.ToString();
                groups.TryGetValue(key,out int count);
                groups[key]=count+1;
                if(count<2 && groups.Count<12)Record.Event("projector",$"group={key} name={p.name} material={p.material?.name}");
            }
            foreach(var s in groups)Record.Event("projectorCount",$"group={s.Key} n={s.Value}");
        }
        catch(Exception e) { Record.Event("projectorAuditSkipped",e.GetType().Name+" "+e.Message); }
    }

    void HideSilhouettes()
    {
        try
        {
            // The tactical through-wall effect otherwise paints whole squads across the sight.
            var pass=Passes.Silhouette(matchPasses,Camera);
            if(pass==null) { Record.Event("silhouette","no flat pass");return; }
            bool before=pass.enabled;
            if(before) undo.Push(()=>
            {
                pass.enabled=before;
                Record.Event("silhouette",$"restored={pass.enabled==before} before={before}");
            });
            pass.enabled=false;
            Record.Event("silhouette",$"suspended={!pass.enabled} before={before}");
        }
        catch(Exception error) { Record.Fault("silhouettes",error); }
    }

    void TacticalMarkers()
    {
        // Tactical overlays are drawn after scene depth. Suspend only their two named passes.
        // Leave the floor, stencil, weather, visibility and fog passes alone.
        foreach(var group in Passes.Terrain(matchPasses,Camera))
        {
            if(!group || !group.isActiveAndEnabled || group.gameObject.name!="OutlineGroundVolume" ||
               group.injectionPoint!=CustomPassInjectionPoint.BeforePostProcess || group.customPasses==null) continue;
            for(int i=0;i<group.customPasses.Count;i++)
            {
                var pass=group.customPasses[i];
                if(pass==null || !pass.enabled || pass.name is not ("Ground Outline Pass" or "Unlit Decal Pass")) continue;
                var name=pass.name;
                undo.Push(()=>
                {
                    if(!group || pass==null) return;
                    pass.enabled=true;
                    Record.Event("groundPass",$"name={name} restored={pass.enabled}");
                });
                pass.enabled=false;
                Record.Event("groundPass",$"name={name} suspended={!pass.enabled}");
            }
        }
    }
    void HideHud()
    {
        try
        {
            int n=0;
            foreach(var canvas in Obj.FindObjectsOfType<Canvas>())
            {
                if(!canvas || !canvas.enabled || !canvas.isRootCanvas ||
                   canvas.renderMode==RenderMode.WorldSpace || canvas.name==Display.Name) continue;
                if(IsConversation(canvas.name))continue;
                var root=canvas;
                undo.Push(()=>{ if(root) root.enabled=true; });
                hiddenHud.Add(root);
                root.enabled=false;
                n++;
            }
            Record.Event("hud",$"suspended {n} active screen canvases");
        }
        catch(Exception ex){ Record.Fault("HUD mask",ex); }
    }

    // Use a local volume while the view is held. The map's own profiles remain untouched.
    void Focus()
    {
        try
        {
            var hd=Camera.GetComponent<HDAdditionalCameraData>();
            if(hd)
            {
                var aa=hd.antialiasing;
                undo.Push(()=>{ if(hd) hd.antialiasing=aa; });
                hd.antialiasing=HDAdditionalCameraData.AntialiasingMode.FastApproximateAntialiasing;
                Record.Event("focus",$"camera smoothing {aa} to {hd.antialiasing}");
            }
            int mask=hd?hd.volumeLayerMask.value:1,layer=0;
            while(layer<32 && (mask&(1<<layer))==0) layer++;
            if(layer==32) { Record.Event("focus","no camera volume layers"); return; }
            var go=new GameObject("Princeps eye focus");
            go.SetActive(false);
            go.hideFlags=HideFlags.HideAndDontSave;
            go.layer=layer;
            undo.Push(()=>{ if(go) { go.SetActive(false); Obj.Destroy(go); } });
            var profile=ScriptableObject.CreateInstance<VolumeProfile>();
            undo.Push(()=>{ if(profile) Obj.Destroy(profile); });
            profile.hideFlags=HideFlags.HideAndDontSave;
            var depth=ScriptableObject.CreateInstance<DepthOfField>();
            undo.Push(()=>{ if(depth) Obj.Destroy(depth); });
            depth.active=true;
            depth.focusMode.overrideState=true;
            depth.focusMode.value=DepthOfFieldMode.Off;
            profile.components.Add(depth);
            var volume=go.AddComponent<Volume>();
            volume.isGlobal=true;
            volume.priority=50000;
            volume.weight=1;
            volume.sharedProfile=profile;
            go.SetActive(true);
            undo.Push(()=>{ if(go) go.SetActive(false); });
            Record.Event("focus","first-person depth of field off on layer "+layer);
            var blur=ScriptableObject.CreateInstance<MotionBlur>();
            undo.Push(()=>{ if(blur) Obj.Destroy(blur); });
            blur.active=true;
            blur.intensity.overrideState=true;
            blur.intensity.value=0;
            profile.components.Add(blur);
        }
        catch(Exception ex) { Record.Fault("eye focus",ex); }
    }

    internal void Aim(Lens lens)
    {
        if(released) return;
        mount.SetPositionAndRotation(lens.Position.U(),lens.Rotation.U());
        Camera.fieldOfView=lens.Fov;
        if(Record.Inspect) { ObserveCamera();return; }
        if(!captureMouse)return;
        if(Cursor.lockState!=CursorLockMode.Locked) Cursor.lockState=CursorLockMode.Locked;
        RefreshPointer(Cursor.visible);
        if(Cursor.visible) Cursor.visible=false;
    }

    public void Dispose()
    {
        if(released) return;
        released=true;
        int faults=0;
        try { captureHandoff?.Invoke(); }
        catch(Exception e) { ++faults;Record.Fault("commands before release",e); }
        while(undo.Count>0)
            try { undo.Pop()(); }
            catch(Exception ex) { ++faults; Record.Fault("release input",ex); }
        Record.Event("release",$"undoErrors={faults} cursor={Cursor.lockState} visible={Cursor.visible}");
        try { verify?.Invoke(); }
        catch(Exception e) { Record.Fault("release readback",e); }
    }
}
