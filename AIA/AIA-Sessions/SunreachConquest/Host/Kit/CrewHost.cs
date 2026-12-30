using System;
using Princeps.Sunreach;
using Princeps.Transit;
using V=System.Numerics.Vector3;
using Q=System.Numerics.Quaternion;

namespace Princeps.Ground;

internal sealed partial class Session
{
    ExpertKeys panelInput;
    bool boundEntry,crewFault;
    void ReleaseCrew()
    {
        panelInput=default;
        boundEntry=false;
        crewFault=false;
        titan?.Flight?.Operator?.Reset();
    }

    // The existing field sample owns the inputs. Automatic ferries get a
    // seated flight-crew visual during service, never an extra infantry member.
    void PresentCrew(V eye,float dt)
    {
        var seat=titan.Flight.Operator;
        if(seat==null)return;
        var service=Lift;
        var ship=service.Ship;
        var a=ship.State;
        bool piloting=Playing&&trip?.Driving==true;
        bool manual=service.Manual;
        bool bound=control?.Bound==true;
        if(!manual)boundEntry=false;
        else if(piloting&&bound)boundEntry=true;
        bool privateView=!paused&&!overview&&Campaign.Match.Result==Outcome.Open&&
            (piloting||V.DistanceSquared(eye,a.Feet)<36*36)&&Guard();
        var state=new Duty(privateView,!manual,!a.Landed||service.Called||Campaign.West.Count>0,
            piloting,control!=null&&trip!=null&&!trip.Dead,bound,
            control?.Mounted==true||control?.Pending==true,boundEntry);
        var role=state.Role();
        if(role==SeatRole.Empty||crewFault){seat.Hide();return;}
        try
        {
            var flow=ship.Flow;
            var k=panelInput;
            float lateral=flow.Active?V.Transform(flow.Force,Q.Conjugate(a.Rotation)).X/19.62f:0;
            var feed=role==SeatRole.Service
                ?new HelmInput(0,ship.Bank*1.58f,0,2*ship.Feedback.Power-1,0,0,1,0)
                :new HelmInput(k.Pitch,k.Roll,k.Yaw,
                    k.Accelerate?1:k.Brake?-1:2*ship.Feedback.Power-1,
                    ship.Expert.HeadYaw,ship.Expert.HeadPitch,
                    flow.Active?flow.Load:1,lateral,player.Shake<.28f);
            bool eyes=piloting&&!sight.Shoulder;
            // The standalone edition omits extracted native skins.
            // Keep cockpit controls available even without the optional pilot.
            if(role==SeatRole.Bound)seat.Reset();
            else seat.Independent(feed,dt,eyes);
        }
        catch(Exception e)when(e is not OutOfMemoryException)
        {
            seat.Reset();
            crewFault=true;
            Record.Event("crewArt",e.GetType().Name);
        }
    }
}
