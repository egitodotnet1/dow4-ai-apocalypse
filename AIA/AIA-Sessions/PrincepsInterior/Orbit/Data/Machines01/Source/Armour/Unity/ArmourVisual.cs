using System;
using System.IO;
using UnityEngine;
using N=System.Numerics;
using static System.MathF;

namespace Princeps.Transit;

public sealed class ArmourVisual : IDisposable
{
    readonly SceneRig rig;
    readonly bool ork;
    float idleTime;
    public int Draws => rig.Draws;
    public int Triangles => rig.Triangles;
    public const string GuardKey="Baneblade.kit",OrkKey="KillBursta.kit";

    public ArmourVisual(Transform root,int layer,bool ork,Func<string,Stream> load,uint renderingMask=1)
    {
        this.ork=ork;
        rig=new SceneRig(root,layer,renderingMask,load,ork ? OrkKey : GuardKey,ork ? 1 : 0);
    }

    public void Tick(Tank tank,float dt)
    {
        if (!rig.Alive) return;
        if (tank.IsOrk!=ork) throw new ArgumentException("Wrong driver for hull",nameof(tank));
        rig.Seat(tank.State.Feet,tank.State.Rotation);
        for (int id=1;id<=(int)Joint.Coax;id++)
        {
            if (!rig.Has(id)) continue;
            var pose=tank.Pose((Joint)id);
            rig.Pose(id,pose.Offset,pose.Turn);
        }
        if (ork)
        {
            idleTime=IEEERemainder(idleTime+Math.Clamp(Steering.Safe(dt),0,.12f)*(1+1.6f*tank.Feedback.Power),Tau);
            for (int i=0;i<4;i++)
            {
                float amplitude=(.0014f+.0029f*tank.Feedback.Power)*Sin(14*idleTime+i*1.83f);
                var turn=N.Quaternion.CreateFromAxisAngle(N.Vector3.UnitX,amplitude);
                var hub=new N.Vector3(0,4,-6.75f);
                rig.Pose((int)Joint.Stack1+i,hub-N.Vector3.Transform(hub,turn),turn);
            }
        }
        rig.Belt(tank.LeftMetres,tank.RightMetres);
    }

    public void Dispose() => rig.Dispose();
}
