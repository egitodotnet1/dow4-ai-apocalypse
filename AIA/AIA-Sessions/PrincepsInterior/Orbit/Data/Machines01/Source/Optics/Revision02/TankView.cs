using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static System.MathF;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

public sealed class TankView
{
    bool valid,lastOutside;
    float arm, zoom, roll, extra, surge, heave, previousSpeed, kick;
    public void Reset() => valid=false;

    public VehicleLens Solve(Tank tank,IFlightWorld world,float dt,bool outside,bool focus=false,bool comfort=false)
    {
        dt=Math.Clamp(Safe(dt),0,.12f);
        Vector3 axis=tank.Aim;
        Vector3 basePoint=tank.State.Feet;
        Vector3 pivot=basePoint+UnitY*(tank.Height+.73f);
        float speed=Math.Clamp(tank.Speed/19,0,1);
        float end=focus ? 1 : 0;
        zoom=valid && lastOutside==outside ? Ease(zoom,end,17,dt) : end;
        roll=valid ? Ease(roll,tank.Feedback.Sway,9,dt) : 0;
        extra=valid ? Ease(extra,speed,6,dt) : speed;
        float acceleration=valid && dt>.0001f ? (tank.SignedSpeed-previousSpeed)/dt : 0;
        previousSpeed=tank.SignedSpeed;
        float grade=tank.State.Velocity.Y;
        surge=valid ? Ease(surge,Math.Clamp(acceleration/18,-1,1),7,dt) : 0;
        heave=valid ? Ease(heave,Math.Clamp(grade/5,-1,1),6,dt) : 0;
        kick=valid ? Ease(kick,tank.Feedback.Shake,19,dt) : 0;
        float comfortGain=comfort ? 0 : 1-zoom*.58f;
        pivot-=UnitY*heave*.23f*comfortGain;
        // Hold the rear tracks in frame through a turn. The taller Ork
        // casemate and its aft stack need a longer, lower viewing arm.
        float length=(tank.IsOrk ? 28.0f : 24.75f)+extra*2.7f+zoom*3.9f;
        Vector3 mark=tank.Nose+axis*196;
        Vector3 eye=default;
        if (outside)
        {
            Vector3 boom=Normalize(-tank.Sight+UnitY*(tank.IsOrk ? .218f : .241f));
            float gap=DistanceFree(world,pivot,boom*length,.39f);
            if (gap<length-.001f) gap=Max(0,gap-.22f);
            arm=valid ? Min(gap,Ease(arm,gap,7,dt)) : gap;
            eye=pivot+boom*arm;
            float floor=Airframe.Ground(world,eye);
            float safety=(tank.IsOrk ? 18.3f : 15.6f)+(lastOutside ? 0 : .8f);
            if (arm<safety || !float.IsFinite(floor)) outside=false;
            else if (eye.Y<floor+1.4f)
            {
                eye.Y=floor+1.4f;
                outside=!Obstructed(world,pivot,eye,.39f);
            }
        }
        else arm=length;
        lastOutside=outside;
        valid=true;
        if (!outside)
        {
            // Keep the near third of the barrel visible from a sprung periscope.
            Vector3 right=Right(Yaw(axis));
            Vector3 up=Cross(axis,right);
            bool main=tank.Weapon==2;
            float back=main ? tank.IsOrk ? 3.42f : 5.7f : 1.4f;
            float rise=main ? tank.IsOrk ? 1.33f : .81f : .69f;
            // The camera is mounted to the optical housing, not the recoiling tube.
            float stroke=tank.Weapon switch {
                2=>(tank.IsOrk ? 1.32f : .699547f)*tank.MainKick,
                3=>.26157f*tank.HullKick,_=>.048528f*tank.LightKick };
            eye=tank.Nose+axis*(stroke-back)+up*rise+right*(tank.IsOrk ? -.32f : .35f);
            if (tank.IsOrk && tank.Weapon==4)
                eye=basePoint+Transform(new Vector3(0,9.48f,.37f),tank.State.Rotation);
            eye+=comfortGain*(up*(-.061f*heave+.042f*kick)-axis*(.094f*surge+.12f*kick));
            float ground=Airframe.Ground(world,eye);
            if (!float.IsFinite(ground) || eye.Y<ground+.38f || Obstructed(world,pivot,eye,.18f))
                eye=pivot;
        }
        Vector3 line=outside ? Normalize(tank.Sight*196+pivot-eye) : Normalize(mark-eye);
        float tilt=outside ? .149f+zoom*.021f : 0;
        float pitch=-Asin(Math.Clamp(line.Y,-1,1))+tilt;
        Quaternion orientation=Quaternion.CreateFromYawPitchRoll(Yaw(line),pitch,comfort ? 0 : roll);
        float open=(outside ? 62 : 65)+(comfort ? 0 : extra*4);
        return new VehicleLens(eye,orientation,open+((outside ? 52 : 29)-open)*zoom,outside,mark);
    }
}
