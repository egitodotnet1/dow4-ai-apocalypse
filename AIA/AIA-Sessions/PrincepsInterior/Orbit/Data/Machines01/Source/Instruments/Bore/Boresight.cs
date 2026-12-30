using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

// A geometric ray in world metres. Zero is the alternating nose gun, one
// the selected pod. Tank IDs are two (main), three (siege), four (bolter).
public readonly record struct BoreRay(int Weapon,Vector3 Origin,Vector3 Axis,bool Traversing=false)
{
    public bool Valid=>Weapon is >=0 and <=4 && Sane(Origin) && Sane(Axis)
                        && Abs(Axis.LengthSquared()-1)<.0002f;
}

public enum BorePlacement { Hidden, Screen, Outside, Behind }

// Normalized viewport, lower left (0,0). Only draw a dot for Visible. Never
// clamp an out-of-view barrel to the edge as if it were an impact there.
public readonly record struct BoreDot(BorePlacement Placement,Vector2 Viewport,bool Traversing,bool Measured)
{
    public bool Visible=>Placement==BorePlacement.Screen;
    public bool Offscreen=>Placement is BorePlacement.Outside or BorePlacement.Behind;
}

// No camera control, raycast, side test, hit test, trigger, aim correction
// or persistent target. Recompute from the current host lens each frame.
public static class Boresight
{
    public static BoreRay Gun(Tank tank)=>tank==null ? default :
        new(tank.Weapon,tank.Nose,tank.Aim,tank.Traversing);

    public static BoreRay Gun(in AirSight sight,bool rocket=false)
    {
        if(!Unit(sight.Body.Rotation)||!float.IsFinite(sight.Pitch+sight.Yaw))return default;
        Vector3 axis=Forward(sight.Yaw)*Cos(sight.Pitch)+UnitY*Sin(sight.Pitch);
        if(!rocket)return new(0,sight.Nose,axis);
        if(!float.IsFinite(sight.Convergence)||sight.Convergence<=0)return default;
        Vector3 line=sight.Nose+axis*sight.Convergence-sight.NextRocket;
        if(!Sane(line)||line.LengthSquared()<.0001f)return default;
        return new(1,sight.NextRocket,Normalize(line));
    }

    // Prefer the exact accepted discharge on a firing frame. The next call
    // to the aircraft's sight may already point to the opposite pod or gun.
    public static BoreRay Fired(in Discharge shot)=>new(shot.Weapon,shot.Origin,shot.Axis);

    // Supply a positive range only when the host has already authorized that
    // visible surface along this ray. Null gives a neutral reference point.
    // An invalid value hides the cue. Omit the whole call on a lost seat.
    public static BoreDot Project(in VehicleLens lens,float aspect,in BoreRay ray,float? safeRange=null)
    {
        if(!ray.Valid||!Sane(lens.Eye)||!Unit(lens.Turn)||!(aspect>0)||!float.IsFinite(aspect)||
           !(lens.VerticalFov>0&&lens.VerticalFov<179))return default;
        float d=safeRange??(ray.Weapon<=1?240:196);
        if(!(d>0)||!float.IsFinite(d))return default;
        var q=Quaternion.Conjugate(Quaternion.Normalize(lens.Turn));
        var camera=Transform((ray.Origin-lens.Eye)+d*ray.Axis,q);
        if(!Sane(camera))return default;
        if(camera.Z<.01f)return new(BorePlacement.Behind,default,ray.Traversing,safeRange.HasValue);
        float half=Tan(lens.VerticalFov*.5f*Rad)*camera.Z;
        float u=.5f+.5f*camera.X/(half*aspect);
        float v=.5f+.5f*camera.Y/half;
        if(!float.IsFinite(u+v))return default;
        if(u<0||u>1||v<0||v>1)return new(BorePlacement.Outside,default,ray.Traversing,safeRange.HasValue);
        return new(BorePlacement.Screen,new Vector2(u,v),ray.Traversing,safeRange.HasValue);
    }
}
