using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static System.MathF;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

// Parking is geometric. The host assigns a bay and grants access to the common
// section. Neither a vehicle's donor nor the bay gives it ownership of a site.
public sealed class ArmourApproach
{
    public const int Capacity=32;
    public const float Radius=30;
    const float Stop=.95f;
    readonly Vector3[] knots;
    readonly int barrier;
    readonly int exit;
    int start;
    public readonly int From,To;
    public readonly bool EastBay;
    public Waypoints Leg { get; private set; }
    public bool Shared => barrier>=0;
    public bool Holding { get; private set; }
    public Vector3 Goal => knots[^1];
    public Vector3 HoldPoint => knots[Math.Max(0,barrier)];
    public int Count => knots.Length;

    public static bool Site(int id) => id is 6 or 9 or 2 or 11 or 12;

    // Geometric test only. Count at most one living, deployed hull. Supply
    // the physical terrain, never the visual grid used by an airborne camera.
    public static bool InPosition(Tank tank,int id,IFlightWorld ground)
    {
        if (tank==null || ground==null || !Site(id) || tank.Speed>=3) return false;
        var state=tank.State;
        var at=state.Feet;
        if (!Sane(at) || !Unit(state.Rotation)) return false;
        var centre=SunreachRoads.Stop(id,ground);
        if (Flat(at-centre).LengthSquared()>Radius*Radius || Abs(at.Y-centre.Y)>2.5f) return false;
        var gear=tank.IsOrk ? RunningGear.Ork : RunningGear.Guard;
        if (ground is IRoad mask && !mask.Passable(at.X,at.Z,gear.Width)) return false;
        if (!Chassis.Settle(gear,at,tank.Heading,ground,out var support,out var rotation,out _)) return false;
        if (Abs(support.Y-at.Y)>.22f || Abs(Quaternion.Dot(rotation,state.Rotation))<.998f) return false;
        // A low bridge or a crater across a void is not on this plateau.
        float y=support.Y;
        for (int j=1;j<=8;j++)
        {
            var p=Lerp(at,centre,j*.125f);
            float h=ground.Height(p.X,p.Z);
            if (!float.IsFinite(h) || Abs(h-y)>.92f) return false;
            y=h;
        }
        return true;
    }

    static Vector3 Ground(IFlightWorld ground,float x,float z)
    {
        float y=ground.Height(x,z);
        if (!float.IsFinite(y)) throw new ArgumentException("Missing approach height");
        return new(x,y,z);
    }

    public static Vector3 Bay(int id,bool eastBay,IFlightWorld ground)
    {
        var p=SunreachRoads.Stop(id,ground);
        float across=eastBay ? -24.5f : 24.5f;
        return id switch {
            // Keep the casemate's six degrees of depression usable when
            // shooting across the crest. The west bend gives the moving
            // Baneblade room to pass this bay in both directions.
            6=>eastBay ? Ground(ground,31,61) : Ground(ground,2,27),
            9 or 2=>Ground(ground,p.X,p.Z+across),
            12 when eastBay=>Ground(ground,p.X+12,p.Z+21.5f),
            11 or 12=>Ground(ground,p.X-across,p.Z),
            _=>p
        };
    }

    public ArmourApproach(int from,int to,bool eastBay,IFlightWorld ground,bool priority=false)
    {
        ArgumentNullException.ThrowIfNull(ground);
        From=from;
        To=to;
        EastBay=eastBay;
        Span<Vector3> work=stackalloc Vector3[Capacity];
        bool reverse=from==6 && to!=6;
        int a=reverse ? to : from;
        int b=reverse ? from : to;
        int count=SunreachRoads.Copy(a,b,ground,work);
        int split=-1;
        for (int i=0;i<count;i++)
        {
            var p=work[i];
            int id=i==0 ? a : i==count-1 ? b :
                Abs(p.X+718.428f)<.01f ? 9 : Abs(p.X-770.868f)<.01f ? 2 : 0;
            if (Site(id) && id!=6) work[i]=Bay(id,eastBay,ground);
            // Through traffic to a supply point bypasses the opposing spawn.
            // Neither vehicle needs to cross the other's occupied parking bay.
            if (i>0 && i<count-1)
            {
                if (eastBay && Abs(p.X+961)<.01f) work[i]=Ground(ground,-912,-30);
                if (!eastBay && (a==12 || b==12))
                {
                    if (Abs(p.X-915)<.01f) work[i]=Ground(ground,913,-62);
                    if (Abs(p.X-951.5f)<.01f) work[i]=Ground(ground,940,-85);
                }
            }
        }
        if (b==6 && a!=6)
        {
            // The two approaches converge just before the ramp crest. Keep a
            // brake target on the independent part of each lane, in both directions.
            bool west=a is 11 or SunreachRoads.West or 9;
            if (west) split=count-6;
            else
            {
                split=count-5;
                work[split..count].CopyTo(work[(split+1)..]);
                work[split]=Ground(ground,326.32f,141.28f);
                count++;
            }
            count-=2;
            if (!eastBay)
            {
                work[count++]=Ground(ground,17,90);
                work[count++]=Ground(ground,1,72);
                work[count++]=Ground(ground,1,49);
            }
            work[count++]=Bay(6,eastBay,ground);
        }
        else if (a==6) work[0]=Bay(6,eastBay,ground);
        knots=work[..count].ToArray();
        if (reverse) Array.Reverse(knots);
        barrier=split<0 ? -1 : reverse ? 0 : split;
        exit=split<0 ? -1 : reverse ? count-1-split : count-1;
        Select(0,Shared && !priority);
    }

    void Select(int index,bool hold)
    {
        Holding=hold;
        int last=hold ? barrier : knots.Length-1;
        start=Math.Min(index+1,last);
        Leg=new Waypoints(knots.AsSpan(start,last+1-start),Stop);
    }

    // A live vehicle must not be teleported when control changes hands.
    public bool Rejoin(IFlightWorld ground,Vector3 feet,bool priority)
    {
        if (!Sane(feet) || ground==null) return false;
        float y=ground.Height(feet.X,feet.Z);
        if (!float.IsFinite(y) || Abs(feet.Y-y)>1.5f) return false;
        if (ground is IRoad mask && !mask.Passable(feet.X,feet.Z,4.5f)) return false;
        bool hold=Shared && !priority;
        int last=hold ? barrier : knots.Length-1;
        int segment=0;
        float best=Flat(feet-knots[0]).LengthSquared();
        for (int i=0;i<last;i++)
        {
            var v=Flat(knots[i+1]-knots[i]);
            var p=Flat(feet-knots[i]);
            float t=Math.Clamp(Dot(v,p)/v.LengthSquared(),0,1);
            float error=(p-t*v).LengthSquared();
            if (error<=best) { best=error;segment=i; }
        }
        if (best>36) return false;
        Select(segment,hold);
        Leg.Advance(feet);
        return true;
    }

    // Call only with the host's grant. The occupant and weapon state survive.
    public bool Admit(Tank tank,RoadCrew crew)
    {
        if (!Holding || !Stopped(tank,HoldPoint)) return false;
        Select(barrier,false);
        crew.Reset();
        return true;
    }

    static bool Stopped(Tank t,Vector3 p)
    {
        Vector3 d=t.State.Feet-p;
        return t.Speed<1 && Flat(d).LengthSquared()<=2.25f*2.25f && Abs(d.Y)<=1.5f;
    }

    public bool Waiting(Tank t) => Holding && Stopped(t,HoldPoint);
    public bool Parked(Tank t) => !Holding && Stopped(t,Goal);
    public bool Released(Tank t) => !Shared || !Holding && (To==6 ? Parked(t) :
        start+Leg.Index>exit && Flat(t.State.Feet-knots[exit]).LengthSquared()>18*18 || Parked(t));

    public int Copy(Span<Vector3> destination)
    {
        if (destination.Length<knots.Length) throw new ArgumentException("Short approach buffer");
        knots.AsSpan().CopyTo(destination);
        return knots.Length;
    }
}
