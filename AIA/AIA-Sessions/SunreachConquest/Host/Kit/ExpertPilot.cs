using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

// Physical keyboard axes are separate from head angles. The latter never
// participate in lift, rotation, fire direction or the landing aid.
public readonly record struct ExpertKeys(float Pitch, float Roll, float Yaw,
    bool Accelerate, bool Brake, bool HighG, bool Gun, bool Pods, bool Reload,
    float LookRight, float LookUp, bool Centre, bool Level=false);

public sealed class ExpertPilot
{
    public bool Active { get; private set; }
    public bool HighG { get; private set; }
    public float HeadYaw { get; private set; }
    public float HeadPitch { get; private set; }
    public Quaternion Gaze => Quaternion.CreateFromYawPitchRoll(HeadYaw,-HeadPitch,0);
    // Optional, measured separately. No rate reduction unless the host opts in.
    public bool PassengerLimit { get; set; }
    public int Passengers { get; set; }
    public float Payload => PassengerLimit ? Math.Clamp(Passengers/8f,0,1) : 0;
    float rollRate,pitchRate,yawRate;
    float centreYaw,centrePitch,elapsed;
    float launchY;
    bool centring,launching,cruising,level;
    float commandedRoll,commandedPitch;

    public void Enter(Aircraft craft)
    {
        Exit();
        Active=true;
        launching=craft.Landed;
        launchY=craft.Feet.Y;
        cruising=!craft.Landed && craft.Velocity.Length()>35;
    }

    public void Exit()
    {
        Active=HighG=centring=launching=cruising=level=false;
        HeadYaw=HeadPitch=rollRate=pitchRate=yawRate=commandedPitch=commandedRoll=0;
    }

    void Look(ExpertKeys k,float dt)
    {
        if(k.Centre)
        {
            centreYaw=HeadYaw;
            centrePitch=HeadPitch;
            elapsed=0;
            centring=true;
        }
        else if(Abs(Safe(k.LookRight))+Abs(Safe(k.LookUp))>1e-6f)
        {
            centring=false;
            HeadYaw=Math.Clamp(HeadYaw+Safe(k.LookRight),-135*Rad,135*Rad);
            HeadPitch=Math.Clamp(HeadPitch+Safe(k.LookUp),-65*Rad,85*Rad);
        }
        if(!centring)return;
        elapsed+=dt;
        float t=Min(1,elapsed/.16f);
        float remain=1-t*t*(3-2*t);
        HeadYaw=centreYaw*remain;
        HeadPitch=centrePitch*remain;
        if(t>=1)centring=false;
    }

    // Called once per host frame before Ferry.Panel.Apply. Controller input
    // remains compatible with the original ramp and repair interlocks.
    public FlightStick Sample(Aircraft craft,ExpertKeys k,float dt)
    {
        if(!Active || !(dt>0) || !float.IsFinite(dt))return default;
        dt=Min(dt,.12f);
        Look(k,dt);
        level=k.Level;
        commandedRoll=level?0:Axis(k.Roll);
        commandedPitch=level?0:Axis(k.Pitch);
        bool both=k.Accelerate && k.Brake;
        bool thrust=k.Accelerate && !both;
        bool brake=k.Brake && !both;
        float speed=craft.Velocity.Length();
        if(craft.Landed)
        {
            launching=true;
            cruising=false;
            launchY=craft.Feet.Y;
            rollRate=pitchRate=yawRate=0;
        }
        if(launching && craft.Feet.Y-launchY>=16)launching=false;
        if(!launching && (thrust || speed>=43 && !brake))cruising=true;
        if(brake && speed<34)cruising=false;
        HighG=(both||k.HighG) && !craft.Landed && speed>30;
        float lift=thrust && launching ? 1 : brake && speed<12 ? -.30f : 0;
        float drive=brake ? (speed>34 ? -1 : 0) : cruising ? 1 : 0;
        float pull=commandedPitch*(HighG?82:60)*Rad*dt;
        return new(drive,commandedRoll,lift,Axis(k.Yaw),0,pull,thrust,
            k.Gun,k.Pods,k.Reload);
    }

    // Integrate angular velocity analytically. A released key decays instead
    // of replaying a backlog of mouse motion. A reversed key brakes immediately.
    static float AxisStep(ref float rate,float demand,float dt,float response)
    {
        float old=rate;
        rate=demand+(old-demand)*Exp(-response*dt);
        float angle=demand*dt+(old-rate)/response;
        if(Abs(rate)<1e-6f)rate=0;
        return angle;
    }
    internal Quaternion Turn(Quaternion q,FlightStick s,float h,float speed,float gap)
    {
        if(level)
        {
            rollRate=pitchRate=yawRate=0;
            Vector3 forward=Transform(UnitZ,q);
            float headingGoal=Flat(forward).LengthSquared()>.0001f ? Yaw(forward)
                : Yaw(Cross(Transform(UnitX,q),UnitY));
            var goal=Quaternion.CreateFromAxisAngle(UnitY,headingGoal);
            float angle=2*Acos(Math.Clamp(Abs(Quaternion.Dot(q,goal)),0,1));
            float step=h*110*Rad;
            return angle<=step ? goal : Quaternion.Normalize(Quaternion.Slerp(q,goal,step/angle));
        }
        float room=Math.Clamp((gap-1.5f)/14,0,1);
        float wing=Math.Clamp((speed-10)/34,0,1);
        float turn=s.MousePitch/h;
        float yaw=Axis(s.Rudder)*(72-46*wing)*Rad;
        // LandingAid can trim yaw and pitch on neutral Ctrl. Its strafe is
        // translational. Never reinterpret a drift correction as an aileron.
        if(commandedPitch==0)turn=0;
        if(Payload>0)
        {
            float rate=(HighG?82:60)*(1-.40f*Payload)*Rad;
            float budget=(HighG?5.7f:5.4f)*VectorDrive.G;
            float allowable=Max(.1f,(budget-VectorDrive.G)/Max(1,speed));
            float limit=Min(rate,allowable);
            float total=Sqrt(turn*turn+yaw*yaw);
            if(total>limit)
            {
                float scale=1-Payload+Payload*limit/total;
                turn*=scale;
                yaw*=scale;
            }
        }
        float roll=AxisStep(ref rollRate,-commandedRoll*(90+90*wing)*Rad*room,h,30);
        float pitch=AxisStep(ref pitchRate,turn*room,h,24)+(commandedPitch==0?s.MousePitch:0);
        float heading=AxisStep(ref yawRate,yaw,h,26)+s.MouseYaw;
        return Quaternion.Normalize(q*Quaternion.CreateFromYawPitchRoll(heading,-pitch,roll));
    }
    internal FlightStick Translation(FlightStick s)
        => commandedRoll==0 ? s : s with {Strafe=0};
}
