// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
using System.IO;
namespace Demeisen.F30.Interior;

// Only the sampled upper body uses this filter. Foot contact, machine movement and shot timing are independent.
// Track critically damped rotation vectors relative to the exact local bind pose.
internal sealed class Follow
{
    const float ToDegrees=180/MathF.PI;
    readonly Quaternion basis;
    readonly float limit,rate;
    Vector3 input,output;
    double time;
    bool seen;
    internal float PeakStep { get; private set; }
    internal float PeakSpeed { get; private set; }
    internal int Limited { get; private set; }

    static Quaternion Unit(Quaternion q)
    {
        float norm=q.LengthSquared();
        if(!float.IsFinite(norm)||MathF.Abs(norm-1)>.005f)
            throw new InvalidDataException("Invalid pose sample");
        return Quaternion.Normalize(q);
    }

    internal Follow(Quaternion bind,float allowed)
    {
        if(!(allowed>1&&allowed<=45))throw new InvalidDataException("Local arc");
        basis=Unit(bind);
        // Keep the existing bound, allowing for the engine's single precision transform readback.
        limit=allowed-.12f;
        rate=allowed<=13?110:175;
    }

    static Vector3 Restrict(Vector3 v,float length)
    {
        float size=v.Length();
        return size>length?v*(length/size):v;
    }

    Vector3 Goal(Quaternion sample)
    {
        var q=Quaternion.Normalize(Quaternion.Conjugate(basis)*Unit(sample));
        var d=new Vector3(q.X,q.Y,q.Z);
        if(q.W<0)d=-d;
        float mag=d.Length();
        if(mag<1e-7f)return Vector3.Zero;
        float angle=2*ToDegrees*MathF.Atan2(mag,MathF.Abs(q.W));
        return d*(MathF.Min(angle,limit)/mag);
    }

    Quaternion Rotation()
    {
        float angle=output.Length();
        if(angle<1e-6f)return basis;
        var local=Quaternion.CreateFromAxisAngle(output/angle,angle/ToDegrees);
        return Quaternion.Normalize(basis*local);
    }

    internal Quaternion Step(Quaternion sample,double now)
    {
        if(!double.IsFinite(now)||now<0||(seen&&now<time-1e-8))
            throw new InvalidDataException("Reversed pose clock");
        var target=Goal(sample);
        if(!seen)
        {
            seen=true;
            time=now;
            input=output=target;
            return Rotation();
        }
        if(now<=time)return Rotation();
        float dt=(float)(now-time);
        float k=38*dt;
        float fall=MathF.Exp(-k);
        // Closed-form response of two cascaded first-order filters to the latest measured position.
        Vector3 smooth=target+fall*((output-target)+k*(input-target));
        input=Restrict(target+fall*(input-target),limit);
        Vector3 difference=smooth-output;
        float step=MathF.Min(rate*dt,6.25f);
        if(difference.LengthSquared()>step*step)++Limited;
        var movement=Restrict(difference,step);
        if(!float.IsFinite(movement.LengthSquared())||dt<=0)throw new InvalidDataException("Invalid motion");
        PeakStep=MathF.Max(PeakStep,movement.Length());
        PeakSpeed=MathF.Max(PeakSpeed,movement.Length()/dt);
        output=Restrict(output+movement,limit);
        time=now;
        return Rotation();
    }
}
