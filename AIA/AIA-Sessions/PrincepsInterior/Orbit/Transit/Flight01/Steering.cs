using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

internal static class Steering
{
    internal const float Rad = PI / 180f;
    internal static bool Sane(Vector3 v) => float.IsFinite(v.LengthSquared());
    internal static bool Unit(Quaternion q) => q.LengthSquared() is > .97f and < 1.03f;
    internal static float Safe(float f) => float.IsFinite(f) ? f : 0;
    internal static float Axis(float f) => Math.Clamp(Safe(f), -1, 1);
    internal static float Angle(float a) => IEEERemainder(a, Tau);
    internal static float Change(float a, float b, float delta) => a + Math.Clamp(b-a, -delta, delta);
    internal static float Ease(float a, float b, float rate, float dt) => a + (b-a)*(1-Exp(-rate*dt));
    internal static float Yaw(Vector3 v) => Atan2(v.X, v.Z);
    internal static float Yaw(Quaternion q) => Yaw(Transform(UnitZ,q));
    internal static Vector3 Flat(Vector3 v) => new(v.X,0,v.Z);
    internal static Vector3 Forward(float a) => new(Sin(a),0,Cos(a));
    internal static Vector3 Right(float a) => new(Cos(a),0,-Sin(a));

    internal static Vector3 Limit(Vector3 v, float max)
    {
        float n = v.LengthSquared();
        return n > max*max ? v*(max/Sqrt(n)) : v;
    }

    internal static float DistanceFree(IFlightWorld world,Vector3 from,Vector3 delta,float radius)
    {
        float length = delta.Length();
        if (length < .0001f) return length;
        float hit = world.Sweep(from,delta/length,length,radius);
        return float.IsFinite(hit) ? Math.Clamp(hit,0,length) : 0;
    }

    internal static bool Obstructed(IFlightWorld world,Vector3 start,Vector3 end,float radius)
    {
        Vector3 delta = end-start;
        return DistanceFree(world,start,delta,radius) < delta.Length()-.0001f;
    }
}

// All times in game seconds. A tap fires on the first eligible tick. Magazine
// progress survives seating changes, and a long render frame cannot bank a burst.
internal sealed class Magazine
{
    readonly int capacity;
    readonly float period, service;
    float wait, remaining;
    internal int Left { get; private set; }
    internal float ReadyIn => Max(wait,remaining);
    internal float Loading => remaining <= 0 ? 0 : remaining/service;
    internal int Count { get; private set; }

    internal Magazine(int rounds,float roundsPerSecond,float reloadSeconds)
    {
        Left = capacity = rounds;
        period = 1/roundsPerSecond;
        service = reloadSeconds;
    }

    internal void Reset()
    {
        Left = capacity;
        Count = 0;
        wait = remaining = 0;
    }

    internal void Tick(float dt, bool reload)
    {
        wait = wait > 0 ? wait-dt : 0;
        if (remaining > 0)
        {
            remaining = Max(0,remaining-dt);
            if (remaining <= 0) Left = capacity;
        }
        if (reload && Left < capacity && remaining <= 0) remaining = service;
    }

    internal bool Consume()
    {
        if (wait > .00001f || remaining > 0 || Left < 1) return false;
        wait += period;
        if (--Left == 0) remaining = service;
        Count++;
        return true;
    }

    internal void Release() => wait = Max(0,wait);
}
