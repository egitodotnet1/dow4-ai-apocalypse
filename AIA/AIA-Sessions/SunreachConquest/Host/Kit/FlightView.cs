using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

public readonly record struct VehicleLens(Vector3 Eye,Quaternion Turn,float VerticalFov,bool Outside,Vector3 Mark);

// A pure pose for the host's existing lens. The gun line never depends on lens
// movement. The host supplies a measured seat anchor in the airframe's skid frame.
public sealed class FlightView
{
    float arm, extra, roll, zoom, zoomRate, strain;

    // Critical damping in simulation seconds. A quick reversal retains the
    // current rate. Discard only subpixel tails at either end of the travel.
    void Focus(bool held,float dt)
    {
        float goal=held ? 1 : 0;
        if (!valid) {zoom=goal;zoomRate=0;return;}
        if (!(dt>0)) return;
        const float frequency=28;
        float x=zoom-goal;
        float v=zoomRate+frequency*x;
        float decay=Exp(-frequency*dt);
        zoom=Math.Clamp(goal+(x+v*dt)*decay,0,1);
        zoomRate=(zoomRate-frequency*v*dt)*decay;
        if (Abs(zoom-goal)<.0002f && Abs(zoomRate)<.006f)
        {
            zoom=goal;
            zoomRate=0;
        }
    }

    bool valid;
    public void Reset() { valid = false; }

    public VehicleLens Solve(Valkyrie pilot, IFlightWorld world,Vector3 localEye,float dt,
                             bool outside,bool focus=false,bool comfort=false)
    {
        dt = Math.Clamp(Safe(dt),0,.12f);
        var expert=pilot.Expert;
        if(expert.Active)focus=false;
        bool validBefore=valid;
        float lastZoom=zoom;
        Focus(focus,dt);
        var craft = pilot.State;
        Vector3 cabin = craft.Feet + Transform(localEye,craft.Rotation);
        Vector3 pivot = craft.Feet + Transform(UnitY*5.24f,craft.Rotation);
        Vector3 dir = pilot.Aim;
        Vector3 mark = pilot.Nose + dir*240;
        bool vector=pilot.PilotEnabled;
        var gaze=expert.Active ? Quaternion.Normalize(craft.Rotation*expert.Gaze) : craft.Rotation;
        Vector3 up=vector?Transform(UnitY,gaze):UnitY;
        if(expert.Active)dir=Transform(UnitZ,gaze);
        float speed = Math.Clamp((vector?craft.Velocity.Length():pilot.Speed)/99,0,1);
        float lean = comfort ? 0 : pilot.Bank*(outside ? .12f : .19f);
        extra = valid ? Ease(extra,speed,4.5f,dt) : speed;
        roll = valid ? Ease(roll,lean,9,dt) : lean;
        // Keep a focused banking wing in view and the firing line above
        // the hull. The extra camera travel uses the same focus curve.
        float target = 34+extra*7+zoom*12;
        Vector3 eye = cabin;
        if (outside)
        {
            Vector3 boom = Normalize(-dir + up*(.31f-.10f*zoom));
            float length = DistanceFree(world,pivot,boom*target,.42f);
            if (length<target-.001f) length = Max(0,length-.22f);
            // A wall can still shorten the full swept length immediately.
            float follow=arm+Max(0,zoom-lastZoom)*12;
            arm = valid ? Min(length,Ease(follow,length,7,dt)) : length;
            eye = pivot+boom*arm;
            float ground = Airframe.Ground(world,eye);
            if (!float.IsFinite(ground) || arm<20.5f) outside=false;
            else if (eye.Y<ground+1.1f)
            {
                eye.Y = ground+1.1f;
                outside = !Obstructed(world,pivot,eye,.42f);
            }
        }
        else arm = target;
        valid = true;
        if (!outside) eye = cabin;
        // Fixed local seat, fixed projection. No speed zoom, horizon correction,
        // recoil or tracking of a nose convergence point in the cockpit.
        if(expert.Active && !outside)
            return new VehicleLens(cabin,gaze,68,false,mark);
        if(expert.Active)
        {
            Vector3 centre=Transform(Normalize(pivot-eye),Quaternion.Conjugate(gaze));
            var follow=Quaternion.CreateFromYawPitchRoll(Yaw(centre),
                -Asin(Math.Clamp(centre.Y,-1,1))-.10f,0);
            return new VehicleLens(eye,Quaternion.Normalize(gaze*follow),61,true,mark);
        }
        // Keep the camera behind and above the silhouette, leaving the upper
        // two thirds free. Project Mark for the reticle, including parallax.
        Vector3 look = Normalize(mark-eye);
        float bias = outside ? -.061f*(1-zoom) : 0;
        Quaternion turn = Quaternion.CreateFromYawPitchRoll(Yaw(look),
            -Asin(Math.Clamp(look.Y,-1,1))-bias,roll);
        if(vector)
        {
            Vector3 local=Transform(look,Quaternion.Conjugate(craft.Rotation));
            turn=Quaternion.Normalize(craft.Rotation*Quaternion.CreateFromYawPitchRoll(
                Yaw(local),-Asin(Math.Clamp(local.Y,-1,1))-bias,0));
        }
        // Keep the seat rigid. Compress peripheral FOV gently under load.
        float demand=vector && pilot.Flow.Active ? Math.Clamp((pilot.Flow.Load-2)/7,0,1) : 0;
        strain=validBefore ? Ease(strain,demand,5,dt) : demand;
        float expansion = comfort ? 0 : extra*7-(vector?strain*1.6f:0);
        float open = (outside ? 61 : 68)+expansion;
        float fov = zoom==1 ? 42 : open+(42-open)*zoom;
        return new VehicleLens(eye,turn,fov,outside,mark);
    }
}
