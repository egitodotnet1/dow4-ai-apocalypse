using System;
using System.Numerics;
using static Princeps.Transit.Steering;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// CalderaDuel. Leave room for the full airframe on all four sides of the
// world border. The visual landscape beyond the field is never flyable.
internal static class Airframe
{
    internal const float Ceiling = 390, Edge = 1236;
    internal static readonly Vector3 Gun = new(.429778f,1.610205f,15.426457f);
    internal static readonly Vector3 Port = new(-7.64f,2.24f,3.82f);
    internal static readonly Vector3 Starboard = new(7.64f,2.24f,3.82f);

    // Swept volumes in the measured skid frame. Sweep old -> proposed pose
    // including rotation, so a stopped turn cannot pass a wing through a tower.
    static readonly Vector4[] Hull =
    {
        new(0,3.8f,3,3.64f), new(0,3.8f,8,2.38f), new(0,1.68f,14.28f,1.21f),
        new(-9.1f,3.15f,2.64f,2.88f), new(9.1f,3.15f,2.64f,2.88f),
        new(-4.1f,6.4f,-5,2.45f), new(4.1f,6.4f,-5,2.45f),
        new(-4.1f,7.46f,-13.14f,2.64f), new(4.1f,7.46f,-13.14f,2.64f)
    };

    internal static float Ground(IFlightWorld world,Vector3 feet)
        => world.Height(feet.X,feet.Z);

    internal static float Floor(IFlightWorld world,Vector3 feet,Quaternion turn)
    {
        float y = Ground(world,feet);
        foreach (Vector4 gauge in Hull)
        {
            Vector3 p = Transform(new Vector3(gauge.X,gauge.Y,gauge.Z),turn);
            y = Max(y,Ground(world,feet+p)-p.Y+gauge.W);
        }
        return y;
    }

    internal static bool Blocked(IFlightWorld world,Aircraft craft,Vector3 to,Quaternion turn)
    {
        foreach (Vector4 gauge in Hull)
        {
            Vector3 p = new(gauge.X,gauge.Y,gauge.Z);
            Vector3 a = craft.Feet + Transform(p,craft.Rotation);
            Vector3 b = to + Transform(p,turn);
            if (Obstructed(world,a,b,gauge.W)) return true;
        }
        return false;
    }

    internal static Vector3 Restrain(Vector3 p,Vector3 v)
    {
        float Bound(float x,float speed,float limit)
        {
            float distance = Max(0,limit-CopySign(1,speed)*x);
            return CopySign(Min(Abs(speed),Sqrt(2*25*distance)),speed);
        }
        return new(Bound(p.X,v.X,Edge),v.Y>0 ? Bound(p.Y,v.Y,Ceiling) : v.Y,Bound(p.Z,v.Z,Edge));
    }
}
