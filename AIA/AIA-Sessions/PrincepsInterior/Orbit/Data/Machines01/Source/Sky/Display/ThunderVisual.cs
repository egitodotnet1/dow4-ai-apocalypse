using System;
using System.IO;
using UnityEngine;
using N=System.Numerics;

namespace Princeps.Transit;

// This donor's Hull and both exhaust markers have the same transform to
// 15 microunits. Draw it rigidly once, including its six forward tubes.
public sealed class ThunderVisual : IDisposable
{
    readonly SceneRig rig;
    public const string Key=ThunderHull.Key;
    public int Draws=>rig.Draws;
    public int Triangles=>rig.Triangles;

    public ThunderVisual(Transform parent,int layer,Func<string,Stream> load,uint renderingMask=1)
    {
        rig=new SceneRig(parent,layer,renderingMask,load,Key,ThunderHull.Index);
        if(rig.Draws==1&&rig.Triangles==1587)return;
        rig.Dispose();
        throw new InvalidDataException("Guard patrol rig");
    }

    public void Tick(Aircraft pose,bool visible)
    {
        if(!rig.Alive)return;
        if(!visible||!Steering.Unit(pose.Rotation)||!Steering.Sane(pose.Feet))
        {
            Clear();
            return;
        }
        rig.Seat(pose.Feet,pose.Rotation);
    }

    public void Clear()
    {
        if(rig.Alive&&rig.Root.gameObject.activeSelf)rig.Root.gameObject.SetActive(false);
    }

    // Translate only the paint used by the existing effects pool. Simulation
    // retains weapon 0/1 and direct hits with zero splash. The heavy laser gets
    // a tracer rather than a detonation. Call only on an accepted impact ray.
    public static bool Fire(StrikeFX effects,int actor,in Discharge shot,N.Vector3 end,
        ImpactKind kind,Signs allowed,N.Vector3 normal=default)
    {
        if(effects==null||shot.Weapon is not(0 or 1)||shot.Radius!=0)return false;
        var paint=shot with{Weapon=shot.Weapon==1?0:4};
        return effects.Fire(actor,paint,end,kind,false,allowed,normal);
    }

    public void Dispose()=>rig.Dispose();
}
