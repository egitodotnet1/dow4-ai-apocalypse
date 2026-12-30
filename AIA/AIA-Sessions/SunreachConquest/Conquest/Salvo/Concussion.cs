using System;
using System.Numerics;
using Princeps.Transit;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// One listener, one crossing per wave. The earlier low movement comes from the
// public walking machine. It contains no end point, victim or terrain query.
internal readonly record struct Concussion(Vector3 Shift,Vector3 Radians,float Tremor,float Front,float Weight)
{
    internal const float ThroughGround=1580;

    internal static Concussion Read(RailWitness ear,Vector3 eye,Vector3 up,float open,float setting,float aim)
    {
        if(!ear.Active||(ear.Allowed&Signs.Muzzle)==0||!(setting>0))return default;
        var delta=eye-ear.Shot.Origin;
        float d=delta.Length();
        if(!float.IsFinite(d)||!(d>=0))return default;
        var away=d<.001f?up:delta/d;
        float gain=(.23f+.77f/Sqrt(1+d*d/(500*500)))*
            Math.Clamp(setting,0,1)*(1-.91f*Math.Clamp(aim,0,1))*(.41f+.59f*Math.Clamp(open,0,1));
        float age=ear.Age-d/ThroughGround;
        float ground=age>=0&&age<2.55f?Min(1,age*14)*Exp(-age*1.62f)*
            (.55f*Sin(age*36.13f)+.31f*Sin(age*51.71f)+.14f*Sin(age*18.22f)):0;
        // On a long delay the two beats are separated by quiet air.
        float pressure=ear.Report.Heard?Kick(ear.Report.Age):0;
        float contact=ear.Hit&&ear.Collision.Heard?.57f*Kick(ear.Collision.Age):0;
        float pass=ear.Allowed==Signs.All&&ear.Passage.Heard?.62f*Kick(ear.Passage.Age):0;
        float force=Math.Clamp(pressure+contact+pass,-1,1);
        float r=ground*.41f+force;
        float drag=ear.Report.Heard?Swirl(ear.Report.Age):0;
        var push=(up*(.014f*r-.0042f*drag)+away*(.0195f*force+.0025f*ground))*gain;
        if(push.LengthSquared()>.035f*.035f)push=Normalize(push)*.035f;
        // Lens rotation in the camera's own axes. No change to the aim ray,
        // body pose or movement. Preserve the reticle while using the sights.
        float comfort=gain*(1-Math.Clamp(aim*1.45f,0,1));
        var vibration=new Vector3(-.0098f*r+.0017f*drag,.0025f*drag-.0013f*r,
                                    .0104f*drag-.0032f*ground+.0055f*force);
        return new(push,comfort*vibration,ground*gain,force*gain,gain);
    }

    static float Kick(float t)
    {
        if(!(t>=0&&t<1.7f))return 0;
        return Exp(-4.16f*t)*(.76f*Cos(33.22f*t)+.19f*Cos(67.4f*t)+.05f*Cos(16.48f*t));
    }
    static float Swirl(float t)
    {
        if(!(t>=0&&t<2))return 0;
        return Exp(-2.92f*t)*(.78f*Sin(21.65f*t)+.22f*Sin(47.11f*t));
    }
    internal Quaternion Apply(Quaternion q)=>Radians==Zero?q:
        Quaternion.Normalize(q*Quaternion.CreateFromYawPitchRoll(Radians.Y,Radians.X,Radians.Z));
}
