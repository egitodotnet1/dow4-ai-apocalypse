using System;
using System.IO;
using UnityEngine;

namespace Princeps.Transit;

// Passive owned hull. No borrowed components, animator clones or colliders.
public sealed class RotaryVisual : IDisposable
{
    readonly SceneRig rig;
    readonly Transform pilot;
    readonly RotorMotion motion;
    readonly bool transport;
    bool showing=true;
    public const string EscortKey="Deffkopta.kit",FerryKey="Warkopta.kit";
    public int Draws => rig.Draws;
    public int Triangles => rig.Triangles;
    public RotorMotion Motion => motion;

    public RotaryVisual(Transform parent,int layer,bool transport,Func<string,Stream> load,uint renderingMask=1)
    {
        this.transport=transport;
        motion=new RotorMotion(transport);
        rig=new SceneRig(parent,layer,renderingMask,load,transport ? FerryKey : EscortKey,transport ? 3 : 2);
        try
        {
            pilot=rig.Root.Find("AIA joint 27");
            if (!pilot) throw new InvalidDataException("Ork pilot");
        }
        catch { rig.Dispose();throw; }
    }

    public void Tick(Aircraft pose,Response feedback,float doors,float ramp,float dt,
                     bool occupied=true,bool hidePilot=false)
    {
        if (!rig.Alive) return;
        motion.Tick(dt,pose,feedback,doors,ramp,occupied);
        bool visible=occupied && !hidePilot;
        if (showing!=visible)
        {
            pilot.gameObject.SetActive(visible);
            showing=visible;
        }
        int end=transport ? RotorMotion.Starboard : RotorMotion.Ramp-1;
        for (int i=RotorMotion.First;i<=end;i++)
        {
            var part=motion.Pose(i);
            rig.Pose(i,part.Offset,part.Turn);
        }
        rig.Seat(pose.Feet,pose.Rotation);
    }

    public void Dispose() => rig.Dispose();
}
