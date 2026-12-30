using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static System.MathF;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

public readonly record struct FlightFlow(bool Active,float Speed,float Capture,float Load,
    float Intake,float JetSpeed,float Downwash,float Condensation,Vector3 Exhaust,
    Vector3 Reaction,Vector3 Air)
{
    public const float Throat=5.05454f, Outlet=2.27824f, Density=1.18f;
    public float InletSpeed=>Intake/(Density*Throat);
    public float ExitFlux=>Intake/Outlet;
    public Vector3 Wake=>Exhaust*JetSpeed-Air;
    public Vector3 Force=>-Wake*Intake;
}

internal sealed class VectorDrive
{
    internal const float G=9.80665f, Mass=12500;
    internal float Roll, Drag, Thrust;
    internal double EngineWork, DragWork, LimitWork;
    float pitchQueue,yawQueue;
    internal void Reset()
    {
        pitchQueue=yawQueue=Roll=Drag=Thrust=0;
        EngineWork=DragWork=LimitWork=0;
    }

    static float Blend(float x)
    {
        x=Math.Clamp(x,0,1);
        return x*x*(3-2*x);
    }

    static float Slew(ref float queue,float input,float dt,float rate)
    {
        queue=Math.Clamp(queue+Safe(input),-.55f,.55f);
        float part=Math.Clamp(queue,-rate*dt,rate*dt);
        queue-=part;
        return part;
    }

    internal Quaternion Turn(Quaternion q,FlightStick s,float dt,float speed,float gap)
    {
        float wing=Blend((speed-12)/42);
        float pitch=Slew(ref pitchQueue,s.MousePitch,dt,1.95f-.65f*wing);
        float yaw=Slew(ref yawQueue,s.MouseYaw,dt,2.55f-1.57f*wing)
                  +dt*(Axis(s.Rudder)*1.2f+Axis(s.Strafe)*wing*.54f);
        float target=Math.Clamp(-.44f*Axis(s.Strafe)-yaw/dt*(.17f+.96f*wing),-1.26f,1.26f);
        float next=Ease(Roll,target*Blend(gap/12),6,dt);
        // Undo only our coordinated bank. Keep the inherited attitude, even inverted.
        var baseTurn=q*Quaternion.CreateFromAxisAngle(UnitZ,-Roll);
        Roll=next;
        return Quaternion.Normalize(baseTurn*
            Quaternion.CreateFromYawPitchRoll(yaw,-pitch,Roll));
    }

    static double K(Vector3 v)=>.5*((double)v.X*v.X+(double)v.Y*v.Y+(double)v.Z*v.Z);

    internal FlightFlow Advance(ref Vector3 at,ref Vector3 v,Quaternion q,FlightStick s,float h,float gap)
    {
        Vector3 f=Transform(UnitZ,q),up=Transform(UnitY,q);
        float speed=v.Length(), fore=Axis(s.Forward), lift=Axis(s.Lift);
        Vector3 line=speed>.001f?v/speed:f;
        float ram=Max(0,Dot(v,f));
        float wing=Blend((ram-16)/32);
        float capture=wing*Blend((Dot(line,f)-.56f)/.39f);
        float flight=Blend((speed-22)/24);
        Vector3 gravity=-G*UnitY;
        // Bend the air path with a work-free impulse. Incidence, bank and
        // available dynamic pressure control how fast the path can follow.
        Vector3 requested=(f-line*Dot(f,line))*speed*8 + up*(G+lift*24);
        requested-=line*Dot(requested,line);
        Vector3 normal=Limit(requested,Min(115,.034f*ram*ram))*capture;
        float load=normal.Length()/G;
        Drag=speed*speed*(.00175f+.003f*(1-capture)+.000105f*load*load);
        Drag=Min(Drag,speed*.45f/h);
        float cruise=s.Boost?99:63;
        float drive=fore>0 ? fore*Min(s.Boost?32:23,.00175f*cruise*cruise+
            Math.Clamp((cruise-speed)*.55f,-5,18)) : fore*22;
        Vector3 jet=f*drive;
        // Powered low speed hold. Preserve landing aid's normalized axes.
        float sink=lift*30;
        if (lift<0 && gap<18 && Abs(fore)+Abs(s.Strafe)<.1f)
            sink=Max(sink,-1.85f-.82f*gap);
        float heading=Yaw(f);
        Vector3 ahead=Lerp(Forward(heading),f,Blend((fore-.12f)/.65f));
        Vector3 desired=ahead*(fore*(fore<0?23:cruise))+
            Right(heading)*(Axis(s.Strafe)*(28-10*Min(1,speed/99)))+UnitY*sink;
        Vector3 hover=Limit((desired-v)*4, s.Boost?34:26)-gravity;
        jet=Lerp(hover,jet,flight);
        Thrust=jet.Length();

        // Symmetric kicks around the lift rotation. Midpoint drift gives
        // exact discrete gravity work, including across a speed reversal.
        Vector3 drag=-line*Drag;
        Vector3 kick=(jet+gravity+drag)*(.5f*h);
        Vector3 a=v+kick;
        Vector3 b=a;
        if (normal.LengthSquared()>1e-8f && a.LengthSquared()>1)
        {
            Vector3 axis=Cross(a,normal);
            if(axis.LengthSquared()>1e-9f)
                b=Transform(a,Quaternion.CreateFromAxisAngle(Normalize(axis),normal.Length()*h/a.Length()));
        }
        Vector3 free=b+kick;
        Vector3 path=(v+a+b+free)*(.25f*h);
        EngineWork+=Dot(jet,path);
        DragWork+=Dot(drag,path);
        Vector3 next=FlightLimit.Glide(at,v,free,h,Max(35,(free-v).Length()/h));
        if(next.Y>0)
        {
            float room=Max(0,Airframe.Ceiling-at.Y-.03f-.5f*h*v.Y);
            float slack=38*(.04f+.5f*h);
            next.Y=Min(next.Y,Sqrt(slack*slack+76*room)-slack);
        }
        Vector3 correction=(next-free)*(.5f*h);
        LimitWork+=K(next)-K(free)+G*correction.Y;
        at+=path+correction;
        Vector3 reaction=Transform((next-v)/h-gravity,Quaternion.Conjugate(q));
        v=next;

        // Equivalent fan stream. Account for incident momentum, even at hover.
        // Lighter02 gross inlet flow with induced suction. Exit flux
        // uses the two measured petal openings, before plume spreading.
        const float rhoArea=FlightFlow.Density*FlightFlow.Throat;
        float intake=rhoArea*Sqrt(ram*ram+Thrust*Mass/(2*rhoArea));
        Vector3 outflow=intake>.001f ? -v-jet*(Mass/intake) : Zero;
        float exit=outflow.Length();
        float mist=capture*Blend((load-2)/4)*Blend((speed-42)/25);
        return new(true,v.Length(),capture,reaction.Y/G,intake,exit,Max(0,-outflow.Y-v.Y),
            mist,exit>.001f?outflow/exit:-up,reaction,-v);
    }
}
