using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Field;

// Everything here is in the runner's local metres. Time, stride and canopy travel
// belong to the simulation. No camera, command, input or persistent oscillator.
internal readonly record struct InfantryCarry(Link Offset,float Pull,float Load)
{
    static float Sat(float x)=>Math.Clamp(x,0f,1f);
    static float Ease(float x){x=Sat(x);return x*x*(3-2*x);}
    internal static InfantryCarry Read(Runner r,bool optic)
    {
        if(optic || r.Shoulder || r.View.Shoulder || r.Blocked || r.Servicing ||
           r.Cutting || r.Obstruction>0 || r.Aim>=.7f || r.Held<=0)return default;
        var v=Transform(r.Speed,Quaternion.Conjugate(r.Facing));
        return Sample(r.Age,r.Stride,r.Sway,r.Run,r.AcrossLip?r.Mantle:0,r.Mantle,
            r.Suspended,r.Inflation,r.Rise,v.X,r.GroundAge,r.LastTouchdown,r.Landing,
            Min(r.BobAmount,r.Shake)*Ease(r.Held)*(1-Ease(r.Aim/.7f)),r.Pitch);
    }

    internal static InfantryCarry Sample(float time,float step,float pace,float sprint,float lip,float lift,
        bool air,float fill,float rise,float side,float since,float speed,float impact,float comfort,float pitch)
    {
        float w=Sat(comfort);
        if(w==0)return default;
        float open=air?Ease(fill):since>=0 && speed>0?1-Ease(since/.22f):0, pull=air?Sin(PI*Sat(fill*1.72f)):0;
        pull=Max(0,pull*Abs(pull));
        float catchLine=air?Sin(PI*Ease((fill-.14f)/.86f)):0;
        float drag=air?Ease(-rise/29)*(1-open):0;
        float bank=Math.Clamp(side/9.2f,-1,1)*open;
        float swing=Sin(time*3.25f)*open, travel=Cos(time*3.25f)*open;
        float contact=since>=0 && since<.44f?Sat(speed/6)*Sin(PI*since/.44f)*Exp(-5*since):0;
        float land=Max(Sat(impact),contact);
        float walk=Sat(pace)*(air?0:1)*(1-lift)*(1+.34f*sprint);
        float across=Sin(step-.39f)*walk, heel=Cos(2*step-.61f)*walk;
        float brace=lift*.65f+lip*.35f;
        var d=new Vector3(.009f*across-.024f*bank+.007f*swing+.012f*pull,
            -.007f*heel-.022f*brace+.028f*drag-.047f*catchLine-.016f*open-.03f*land+.006f*travel,
            -.005f*heel-.024f*brace-.023f*drag-.022f*pull-.014f*land-.009f*open);
        // A small rotation about the actual grip, never the feet or camera.
        var q=Quaternion.CreateFromYawPitchRoll(.01f*across-.03f*bank,
            .011f*heel+.049f*brace-.047f*drag+.076f*catchLine+.04f*land,
            -.017f*across+.054f*bank-.011f*swing-.055f*pull);
        var eye=Quaternion.CreateFromAxisAngle(UnitX,-pitch*Runner.Rad);
        return new(new(Transform(d*w,eye),Quaternion.Slerp(Quaternion.Identity,eye*q*Quaternion.Conjugate(eye),w)),pull*w,w);
    }

    internal Link Around(Vector3 grip)=>Load==0?Link.Neutral:Link.Place(grip,grip+Offset.Shift,Offset.Turn);
}
