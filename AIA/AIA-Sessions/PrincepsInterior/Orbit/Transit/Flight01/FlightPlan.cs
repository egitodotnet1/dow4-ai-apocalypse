using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

// The target pose is supplied after the ship moves. Use the instantaneous
// velocity at the pad (which includes the cross product from its yaw).
internal sealed class FlightPlan
{
    internal float Heading, Elevation, Bank;
    internal bool Final { get; private set; }
    internal float AimYaw { get; private set; }
    float goalHeading;
    const float LiftSpeed = 30;
    const float Cruise = 63;
    const float Boost = 99;
    const float Reverse = 23;

    internal void Align(Quaternion attitude)
    {
        Vector3 ahead = Transform(UnitZ,attitude);
        goalHeading = Heading = AimYaw = Yaw(ahead);
        Elevation = Asin(Math.Clamp(ahead.Y,-1,1));
        Bank = 0;
        Final = false;
    }

    internal void Cancel()
    {
        goalHeading = AimYaw = Heading;
        Final = false;
    }

    internal Vector3 Fly(float dt, FlightStick input, Aircraft craft, float groundGap)
    {
        Final = false;
        float fore = Axis(input.Forward), strafe = Axis(input.Strafe), lift = Axis(input.Lift);
        float grip = Sqrt(Max(1,fore*fore+strafe*strafe));
        float mouse = Math.Clamp(Safe(input.MouseYaw),-.9f,.9f);
        goalHeading = Angle(goalHeading+mouse+Axis(input.Rudder)*1.61f*dt);
        goalHeading = Angle(Heading + Math.Clamp(Angle(goalHeading-Heading),-1.31f,1.31f));
        Elevation = Math.Clamp(Elevation+Math.Clamp(Safe(input.MousePitch),-.65f,.65f),-1.22f,1.11f);
        // Hydraulic vectoring takes a moment to slew. The sight moves ahead
        // of the airframe, so small corrections never fight an inertial mouse.
        AimYaw = goalHeading;
        float speed = Flat(craft.Velocity).Length();
        float stop = Math.Clamp(speed/Boost,0,1);
        float turn = Turn(goalHeading,(150-79*stop)*Rad,dt);
        float v = fore*(fore<0 ? Reverse : input.Boost ? Boost : Cruise)/grip;
        float side = strafe*(28-10*stop)/grip;
        float nose = Elevation*Min(1,Max(0,fore)*1.5f);
        float translation = v*Cos(nose);
        float climb = Math.Clamp(lift*LiftSpeed + Max(0,v)*Sin(nose),-54,64);
        // Holding descent close to a pad is a precision landing input.
        if (lift < -.2f && groundGap < 18 && Abs(fore)+Abs(strafe)<.1f)
            climb = Max(climb,-1.85f-Max(0,groundGap)*.82f);
        Roll(dt,turn,strafe,stop,groundGap);
        return Forward(Heading)*translation + Right(Heading)*side + UnitY*climb;
    }

    internal Vector3 Guide(float dt,Command cmd,Aircraft craft,float gap)
    {
        Dock dock = cmd.Target;
        Vector3 offset = dock.Feet - craft.Feet;
        float range = Flat(offset).Length();
        float closure = Flat(craft.Velocity - dock.Velocity).Length();
        float cruise = Max(dock.Feet.Y + 12, cmd.Clearance);
        float height = craft.Feet.Y;
        bool land = cmd.Task == Orders.Land;
        bool near = range < 3 && closure < 3;
        if (!land || range > 7 || closure > 7) Final = false;
        float heading = range > 62 ? Yaw(offset) : Yaw(dock.Rotation);
        float turn = Turn(heading,1.81f,dt);
        AimYaw = goalHeading = Heading;
        Elevation = Ease(Elevation,0,6,dt);
        Roll(dt,turn,0,Min(1,closure/80),gap);
        if (land && near && Abs(Angle(Yaw(dock.Rotation)-Heading))<.085f) Final = true;

        // Brake early enough to retain the dock in sight. Above the target
        // match velocity before committing the last few metres of descent.
        float speed = Min(76,Sqrt(Max(0,2*18*(range-.08f))));
        Vector3 seek = Limit(Flat(offset)*(Final ? 2.85f : 1.64f),speed);
        if (range < .2f) seek = Flat(offset)*2.85f;
        if (!Final && range > 15 && height < cruise-4)
            seek *= Math.Clamp((height-(cruise-28))/24,0,1);
        float error = Final ? offset.Y : cruise-height;
        float descent = Final ? Min(23,1.5f+Max(-error,0)*.71f) : 24;
        float vertical = Math.Clamp(error*(Final ? 1.94f : 1.6f),-descent,35);
        Vector3 carrier = range < 90 ? dock.Velocity : Vector3.Zero;
        return seek + UnitY*vertical + carrier;
    }

    internal Vector3 Brake(float dt)
    {
        Cancel();
        Elevation = Ease(Elevation,0,3,dt);
        Bank = Ease(Bank,0,5,dt);
        return Zero;
    }

    float Turn(float to,float slew,float dt)
    {
        float rate = Math.Clamp(Angle(to-Heading)*(1-Exp(-13*dt))/dt,-slew,slew);
        Heading = Angle(Heading+rate*dt);
        return rate;
    }

    void Roll(float dt,float yawRate,float strafe,float speed,float gap)
    {
        float room = Math.Clamp((gap-.55f)/11,0,1);
        float bank = Math.Clamp(-strafe*.41f - yawRate*(.094f+.77f*speed),-1.10f,1.10f);
        Bank = Ease(Bank,bank*room,5.9f,dt);
    }

    internal Quaternion Attitude(Vector3 v, float gap)
    {
        float room = Math.Clamp((gap-.35f)/13,0,1);
        float fore = Dot(v,Forward(Heading));
        float hunt = Math.Clamp(fore*.0021f, -.055f,.088f);
        float pitch = Elevation*(.28f+.61f*Min(1,Abs(fore)/55)) - hunt;
        return Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(Heading,-pitch*room,Bank*room));
    }
}
