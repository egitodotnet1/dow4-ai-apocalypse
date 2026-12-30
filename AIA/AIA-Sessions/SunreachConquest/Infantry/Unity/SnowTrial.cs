using System;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Obj=UnityEngine.Object;

namespace Princeps.Ground;

internal sealed partial class Lease
{
    // At soldier height the repeating bank passes through the near plane. Only this
    // renderer can be hidden. Leave combat smoke, tactical visibility and the rest
    // of the atmosphere alone. Never change a VFX asset or a material.
    const string sheetName="Dust_Tiling_Environment_Base";
    const string sheetShader="Hidden/VFX/Dust_Tiling_Environment_Base/Simple Loop/Output Particle Shader Graph Octagon - Six-way Smoke Lit";
    void GroundSnow()
    {
        try
        {
            int found=0;
            foreach(var item in Obj.FindObjectsOfType<Renderer>())
            {
                if(!item || !item.enabled || item.forceRenderingOff ||
                    item.gameObject.layer!=0 || item.name!=sheetName)continue;
                var mat=item.sharedMaterial;
                if(!mat || !mat.shader || mat.shader.name!=sheetShader || mat.renderQueue!=3400)continue;
                undo.Push(()=>
                {
                    if(!item)return;
                    item.forceRenderingOff=false;
                    Record.Event("snow",$"restored={!item.forceRenderingOff}");
                    if(item.forceRenderingOff)throw new InvalidOperationException("Ground snow restoration");
                });
                item.forceRenderingOff=true;
                if(item.forceRenderingOff)found++;
            }
            Record.Event("snow",$"scoped={found}");
            if(Record.Inspect)ObserveWar();
        }
        catch(Exception e){Record.Event("snowSkipped",e.GetType().Name);}
    }
    static void ObserveWar()
    {
        int active=0;
        foreach(var volume in Obj.FindObjectsOfType<CustomPassVolume>())
            if(volume && volume.isActiveAndEnabled && volume.gameObject.name=="FogOfWarVolume" && volume.customPasses!=null)
                for(int i=0;i<volume.customPasses.Count;i++)
                    if(volume.customPasses[i]?.enabled==true)active++;
        Record.Event("visibility",$"warPasses={active}");
    }
}
