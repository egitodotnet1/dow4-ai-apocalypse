using System.Numerics;

namespace Princeps.Transit;

// Public host contract for the one pilotable transport. World metres, seconds,
// radians, +Z forward, +Y up. All input sampling stays with Princeps.
public readonly record struct Dock(Vector3 Feet, Quaternion Rotation, Vector3 Velocity);
public readonly record struct Aircraft(Vector3 Feet, Quaternion Rotation, Vector3 Velocity, bool Landed);
public enum Orders { Park, Hold, Approach, Land, Manual }
public readonly record struct FlightStick(
    float Forward=0, float Strafe=0, float Lift=0, float Rudder=0,
    float MouseYaw=0, float MousePitch=0, bool Boost=false, bool Fire=false,
    bool Secondary=false, bool Reload=false);
public readonly record struct Command(
    Orders Task, Dock Target, FlightStick Input, float Clearance, bool RampClear);
public readonly record struct Discharge(
    int Mount, int Weapon, Vector3 Origin, Vector3 Axis, float Damage, float Radius);
public readonly record struct Response(
    float Power, float Lift, float Sway, float Shake, float Impact, bool AtDock);

// Hosts supply authoritative live probes. Clearance is a safe minimum en-route
// world altitude (not AGL). Height returns terrain Y in metres. Sweep returns
// distance along the unit axis, 'range' if clear. Guns emit host requests only.
public interface IFlightWorld
{
    float Height(float x,float z);
    float Sweep(Vector3 point,Vector3 axis,float range,float radius);
    void Fire(Discharge shot);
}

public interface IFlight
{
    Aircraft State { get; }
    Response Feedback { get; }
    void Reset(Aircraft craft);
    void Tick(float dt,Command command,IFlightWorld world);
}

// Provide public sealed class Valkyrie : IFlight with a parameterless constructor.
// The host calls Reset once at creation, then Tick. Mouse values are in radians
// since the previous call. Positive yaw turns right. Positive pitch looks up.
// Axes are normalized [-1,1]. RampClear is false while the ramp blocks lift.
// The host owns occupant safety, drop targets, visual transforms and return to RTS.
