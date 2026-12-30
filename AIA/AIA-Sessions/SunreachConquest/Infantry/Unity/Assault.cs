using System;
using System.IO;
using Princeps.Field;
using UnityEngine;
using V=System.Numerics.Vector3;

namespace Princeps.Ground;

// Camera-local equipment and forearms, built from the private pack once. Never parent to a battle actor.
internal sealed class Assault
{
    readonly GameObject root;
    readonly Transform left,right,bracer,arm;
    float slash=-10,shot=-10;
    internal Assault(Objects owned,string dir,int layer)
    {
        var pack=Path.Combine(dir,"Crew","Guard");
        var pair=new Paired(pack);
        var atlas=Puppet.Map(owned,dir,Paired.Atlas,Paired.Color);
        var material=owned.Surface("assault equipment",Color.white,.53f,.39f,atlas);
        root=owned.Make("assault pair",layer);
        if(Record.Inspect) InspectFinish(material,layer);
        root.SetActive(false);
        Transform Equip(string name,RigidPiece piece,bool sword)
        {
            var part=owned.Make(name,layer);
            part.transform.SetParent(root.transform,false);
            var mesh=owned.Keep(new Mesh());mesh.name=name;
            var points=new Vector3[piece.Points.Length];
            var normals=new Vector3[points.Length];
            var uv=new Vector2[points.Length];
            for(int j=0;j<points.Length;j++)
            {
                var p=piece.Points[j];
                points[j]=p.Point.U();
                normals[j]=p.Normal.U();
                uv[j]=new(p.UV.X,p.UV.Y);
            }
            mesh.vertices=points;mesh.normals=normals;mesh.uv=uv;
            mesh.triangles=piece.Indices;
            mesh.RecalculateBounds();mesh.RecalculateTangents();
            part.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=material;
            renderer.renderingLayerMask=Puppet.InfantryLayer;
            Puppet.Sight(owned,layer,part.transform,new Furniture(sword,false),name+" hand");
            part.transform.localScale=Vector3.one*Paired.Scale;
            return part.transform;
        }
        left=Equip("chainsword",pair.Sword,true);
        right=Equip("bolt pistol",pair.Pistol,false);
        bracer=Puppet.Sight(owned,layer,root.transform,new Furniture(true,true),"left vambrace").transform;
        arm=Puppet.Sight(owned,layer,root.transform,new Furniture(false,true),"right vambrace").transform;
        Record.Event("arms",$"sword={pair.Sword.Indices.Length/3} pistol={pair.Pistol.Indices.Length/3} skin={Paired.Skin} atlas={atlas.width}x{atlas.height}");
    }

    static void InspectFinish(Material surface,int layer)
    {
        Record.Event("modelFinish",$"layer={layer} name={LayerMask.LayerToName(layer)} queue={surface.renderQueue}");
        foreach(string field in new[]{"_SurfaceType","_ZWrite","_AlphaCutoffEnable","_SrcBlend","_DstBlend",
            "_ZTestDepthEqualForOpaque","_ZTestGBuffer","_ZTestTransparent","_StencilRef","_StencilWriteMask","_SupportDecals",
            "_ReceivesSSR","_SpecularOcclusionMode","_AlphaToMask","_BlendMode"})
            if(surface.HasProperty(field)) Record.Event("shaderFlag",field+"="+surface.GetFloat(field));
        foreach(var group in UnityEngine.Object.FindObjectsOfType<UnityEngine.Rendering.HighDefinition.CustomPassVolume>())
        {
            if(!group || !group.isActiveAndEnabled || group.customPasses==null) continue;
            for(int i=0;i<group.customPasses.Count;i++)
            {
                var pass=group.customPasses[i];
                if(pass==null) continue;
                Record.Event("renderStep",$"owner={group.gameObject.name} global={group.isGlobal} spot={group.injectionPoint} pass={pass.name} active={pass.enabled}");
            }
        }
    }

    internal void Reset()
    {
        slash=shot=-10;pendingFlash=false;
        if(root && root.activeSelf) root.SetActive(false);
    }
    internal bool Ready(Runner r,bool blade)
    {
        float now=r.Age;
        if(!r.Equipped || r.Held<.98f || now-slash<Duel.Cut || now-shot<Duel.Shot) return false;
        if(blade) slash=now;
        else {shot=now;pendingFlash=true;}
        return true;
    }
    internal Transform Pistol=>right;
    bool pendingFlash;
    internal bool Flashed(Runner player)
    {
        if(!pendingFlash) return false;
        pendingFlash=false;
        return player.Age-shot>=0 && player.Age-shot<.05f && root.activeSelf;
    }
    internal float SinceCut(Runner p)=>p.Age-slash;

    static void Bind(Transform item,Link hand,Transform sleeve,V wrist,Vector3 elbow)
    {
        item.localPosition=hand.Shift.U();item.localRotation=hand.Turn.U();
        sleeve.localPosition=wrist.U();
        var direction=elbow-wrist.U();
        var up=Math.Abs(direction.normalized.y)>.95f?Vector3.forward:Vector3.up;
        sleeve.localRotation=Quaternion.LookRotation(direction,up);
        sleeve.localScale=new Vector3(Paired.Scale,Paired.Scale,Math.Clamp(direction.magnitude*2.08f,.67f,2.15f));
    }
    internal void Show(Runner r,bool show)
    {
        if(!show || r.Held<.015f)
        {
            if(root.activeSelf) root.SetActive(false);
            return;
        }
        root.transform.SetPositionAndRotation(r.View.Position.U(),r.View.Rotation.U());
        var pose=Duel.At(r.Aim,r.Held,r.Run,r.Sway*r.BobAmount,r.Stride,r.Age,SinceCut(r),r.Age-shot,r.Obstruction);
        Bind(left,pose.Left,bracer,pose.LeftWrist,new Vector3(-.431f,-.539f,-.015f));
        Bind(right,pose.Right,arm,pose.RightWrist,new Vector3(.364f,-.534f,-.036f));
        if(!root.activeSelf) root.SetActive(true);
    }
}

internal sealed partial class Session
{
    Assault pair;
    bool unavailable;
    void FitPair()
    {
        if(!Paired.Fits(control.Identifier) || unavailable) return;
        try
        {
            pair??=new Assault(owned,folder,owned.Foreground(actor.Layer));
            pair.Reset();
            control.PairedKit=true;
        }
        catch(Exception ex)
        {
            unavailable=true;
            Record.Fault("assault presentation",ex);
        }
    }
    void ShowPair()
    {
        if(pair==null) return;
        bool linked=control?.PairedKit==true && control.Bound && !control.Mounted && !control.Pending;
        bool show=linked && !player.View.Shoulder;
        pair.Show(player,show);
        if(linked) control.PairVisible(show);
        if(pair.Flashed(player) && show) training?.Sidearm(player,pair.Pistol);
    }
}
