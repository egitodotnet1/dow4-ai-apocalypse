using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

// Load a host-approved chain once per order. Advance by the segment projection
// or the corner's capture radius, never by lifetime or the closest route index.
public sealed class Waypoints
{
    readonly Vector3[] knots;
    readonly float[] corner;
    readonly float[] remain;
    public int Index { get; private set; }
    public int Count => knots.Length;
    public bool Last => Index==Count-1;
    public Vector3 Point => knots[Index];
    public float DistanceLeft { get; private set; }
    public float Bend => corner[Index];
    public float Stop { get; }

    public Waypoints(ReadOnlySpan<Vector3> route,float stop=1.5f)
    {
        if (route.Length is <1 or >512 || !float.IsFinite(stop) || stop<.5f || stop>30)
            throw new ArgumentException("Check road length and stopping radius",nameof(route));
        Stop=stop;
        knots=route.ToArray();
        corner=new float[Count];
        remain=new float[Count];
        for (int i=Count-1;i>=0;i--)
        {
            if (!Sane(knots[i])) throw new ArgumentException("Check waypoint",nameof(route));
            if (i==Count-1) continue;
            var next=Flat(knots[i+1]-knots[i]);
            float distance=next.Length();
            if (distance<.1f) throw new ArgumentException("Duplicate waypoint",nameof(route));
            remain[i]=remain[i+1]+distance;
            if (i==0) continue;
            var prev=Flat(knots[i]-knots[i-1]);
            if (prev.LengthSquared()>.01f)
                corner[i]=Acos(Math.Clamp(Dot(Normalize(prev),next/distance),-1,1));
        }
        Reset();
    }

    public void Reset()
    {
        Index=0;
        DistanceLeft=remain[0];
    }

    public Vector3 Advance(Vector3 at,bool air=false)
    {
        if (!Sane(at)) throw new ArgumentException("Invalid position",nameof(at));
        while (!Last)
        {
            float length=remain[Index]-remain[Index+1];
            float capture=air ? 26 : 8-4*Min(1,Bend);
            capture=Min(capture,Max(.65f,length*.48f));
            var d=Flat(Point-at);
            if (d.LengthSquared()>capture*capture)
            {
                if (Index==0) break;
                var forward=Normalize(Flat(Point-knots[Index-1]));
                float past=-Dot(d,forward);
                if (past<0 || past>capture || d.LengthSquared()-past*past>capture*capture) break;
            }
            Index++;
        }
        DistanceLeft=remain[Index]+Flat(Point-at).Length();
        return Point;
    }
}

internal sealed class Sighting
{
    int key=-1;
    float time;
    public void Reset() { key=-1;time=0; }
    public bool Ready(MarkedTarget? target,float dt)
    {
        if (target is not { Valid:true } t) {Reset();return false;}
        if (key!=t.Key) {key=t.Key;time=0;}
        time=Min(time+Math.Clamp(Safe(dt),0,.12f),2);
        return time>=.135f;
    }
}
