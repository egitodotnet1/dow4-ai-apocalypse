using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

// Ordered, bidirectional lanes for the Duel02 layout in world metres. Only
// static X,Z are stored. The host resolves heights, live obstructions and teams.
public static class SunreachRoads
{
    public const int West=-1, East=-2;
    public const int MaxKnots=24;
    static readonly int[] Line={11,West,9,2,East,12};
    static readonly Vector2[] WestRamp={
        new(-718.428f,10.488f),
        new(-458f,4f),
        new(-198f,48f),
        new(-20f,196f),
        new(232f,272f),
        new(274f,242f),
        new(244f,176f),
        new(156f,114f),
        new(70f,104f),
        new(33f,62f),
        new(19f,43f)
    };
    static readonly Vector2[] SouthRoad={
        new(-718.428f,10.488f),
        new(-458f,-4f),
        new(-250f,-90f),
        new(-34f,-288f),
        new(112f,-310f),
        new(364f,-224f),
        new(510f,-100f),
        new(770.868f,-31.464f)
    };
    static readonly Vector2[] EastRamp={
        new(770.868f,-31.464f),
        new(510f,-26f),
        new(286f,178f),
        new(156f,114f),
        new(70f,104f),
        new(33f,62f),
        new(19f,43f)
    };
    static readonly Vector2[] GuardSupply={
        new(-961f,17f),
        new(-1002.0537f,-67.2063f)
    };
    static readonly Vector2[] OrkSupply={
        new(951.5f,-38.5f),
        new(1001.9736f,-74.2416f)
    };
    static readonly Vector2[] WestFork={
        new(-961f,17f),
        new(-899f,17f),
        new(-845f,26.312f),
        new(-809f,26.312f),
        new(-718.428f,10.488f)
    };
    static readonly Vector2[] EastFork={
        new(951.5f,-38.5f),
        new(915f,-38.5f),
        new(857f,-23f),
        new(806f,-23f),
        new(770.868f,-31.464f)
    };

    static int Index(int id) => id==6 ? 6 : Array.IndexOf(Line,id);
    public static bool Known(int id) => Index(id)>=0;

    static Vector3 At(Vector2 p,IFlightWorld ground)
    {
        float y=ground.Height(p.X,p.Y);
        if (!float.IsFinite(y)) throw new InvalidOperationException("Missing Sunreach road height");
        return new(p.X,y,p.Y);
    }

    public static Vector3 Stop(int id,IFlightWorld ground)
    {
        ArgumentNullException.ThrowIfNull(ground);
        return At(id switch {
            West=>WestFork[0], East=>EastFork[0], 11=>GuardSupply[^1], 12=>OrkSupply[^1],
            9=>WestFork[^1], 2=>EastFork[^1], 6=>EastRamp[^1],
            _=>throw new ArgumentOutOfRangeException(nameof(id))
        },ground);
    }

    static int Add(Span<Vector3> buffer,IFlightWorld ground,Vector2[] lane,bool backwards)
    {
        for (int i=1;i<lane.Length;i++)
            buffer[i-1]=At(lane[backwards ? lane.Length-1-i : i],ground);
        return lane.Length-1;
    }

    // Do not send a tank over the hot pool when crossing between fronts.
    // The two ramps share the last approach. The low southern road bypasses it.
    static int Link(Span<Vector3> buffer,IFlightWorld ground,int start,int finish)
    {
        int used=0;
        int step=start<finish ? 1 : -1;
        for (int j=start;j!=finish;j+=step)
        {
            int index=Math.Min(j,j+step);
            Vector2[] lane=index switch {
                0=>GuardSupply, 1=>WestFork, 2=>SouthRoad, 3=>EastFork, 4=>OrkSupply,
                _=>throw new ArgumentOutOfRangeException(nameof(finish))
            };
            bool reverse=(index==0 || index==3) ^ (step<0);
            used+=Add(buffer[used..],ground,lane,reverse);
        }
        return used;
    }

    // Includes the start and final stop exactly once. Useful for the map line
    // and for matching a retaken seat to the untravelled part of the route.
    public static int Copy(int from,int to,IFlightWorld ground,Span<Vector3> buffer)
    {
        if (buffer.Length<MaxKnots) throw new ArgumentException("Use MaxKnots",nameof(buffer));
        int a=Index(from),b=Index(to);
        if (a<0 || b<0) throw new ArgumentException("Unknown Sunreach objective");
        buffer[0]=Stop(from,ground);
        if (a==b) return 1;
        int n=1;
        if (a==6)
        {
            a=b<3 ? 2 : 3;
            n+=Add(buffer[n..],ground,a==2 ? WestRamp : EastRamp,true);
        }
        if (b==6)
        {
            b=a<3 ? 2 : 3;
            n+=Link(buffer[n..],ground,a,b);
            return n+Add(buffer[n..],ground,b==2 ? WestRamp : EastRamp,false);
        }
        return n+Link(buffer[n..],ground,a,b);
    }

    public static Waypoints Between(int from,int to,IFlightWorld ground,float stop=1.5f)
    {
        Span<Vector3> knots=stackalloc Vector3[MaxKnots];
        int n=Copy(from,to,ground,knots);
        return new Waypoints(knots[(n>1 ? 1 : 0)..n],stop);
    }

    // Handover is purely an order change. A vehicle that has driven beyond
    // the lane needs a new local approach from its host. Never relocate it.
    public static bool TryRejoin(int from,int to,IFlightWorld ground,Vector3 at,
                                 out Waypoints route,float stop=1.5f)
    {
        route=null;
        if (!Sane(at) || !Known(from) || !Known(to) || ground==null) return false;
        Span<Vector3> knots=stackalloc Vector3[MaxKnots];
        int n=Copy(from,to,ground,knots);
        float best=Flat(at-knots[0]).LengthSquared();
        int resume=n>1 ? 1 : 0;
        for (int i=1;i<n;i++)
        {
            Vector3 d=Flat(knots[i]-knots[i-1]);
            Vector3 v=Flat(at-knots[i-1]);
            float t=Math.Clamp(Dot(v,d)/d.LengthSquared(),0,1);
            float error=(v-t*d).LengthSquared();
            if (error>best) continue;
            best=error;
            resume=i;
        }
        if (best>36) return false;
        float floor=ground.Height(at.X,at.Z);
        if (!float.IsFinite(floor) || MathF.Abs(at.Y-floor)>1.5f) return false;
        if (ground is IRoad mask && !mask.Passable(at.X,at.Z,4.5f)) return false;
        route=new Waypoints(knots[resume..n],stop);
        route.Advance(at);
        return true;
    }
}
