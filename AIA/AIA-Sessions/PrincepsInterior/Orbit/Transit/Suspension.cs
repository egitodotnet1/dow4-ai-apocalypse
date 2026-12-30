using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// One cloth layout in both cameras and collision. The anchor is the
// wearer's shoulder harness, measured upward from the moving boots.
internal readonly struct Suspension
{
    internal readonly Quaternion Turn;
    internal readonly Vector3 Stem,Scale;
    internal Suspension(float height,float amount,float age,Quaternion bearing,Vector3 velocity)
    {
        float t=Math.Clamp(amount,0,1);
        float w=.055f+.945f*t*t*(3-2*t);
        float h=.225f+.775f*Sqrt(t)+.093f*Sin(PI*t);
        float roll=Math.Clamp(velocity.X/11,-1,1)*.103f+.016f*Sin(age*2.12f);
        float lean=-Math.Clamp(velocity.Z/11,-1,1)*.103f+.017f*Sin(age*1.38f);
        Turn=Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(0,lean,roll)*bearing);
        Stem=UnitY*(height*.767f);
        Scale=new(w,h,w);
    }
    internal Vector3 Point(Vector3 vertex)=>Stem+Transform(vertex*Scale,Turn);
}