using System;
using System.Numerics;
using Princeps.Sunreach;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

internal sealed partial class Journey
{
    internal Squadron Friendly {get;set;}
    internal bool Riding {get;private set;}
    internal bool Controls=>Driving||Riding;
    internal Vector3 DriverFeet=>Friendly.Tank.State.Feet+
        Transform(new Vector3(-.85f,2.32f,2.46f),Friendly.Tank.State.Rotation);

    // Return to command leaves the same passenger in this vehicle. The road
    // crew takes the controls without changing the hull pose or its magazine.
    internal bool TakeSeat()
    {
        if(Riding)return Friendly.ResumeSeat(1);
        if(!CanReachDoor()||!Friendly.Enter(1,Feet,Man.Height,.303f))return false;
        Riding=true;
        Man.Interrupt();
        Man.ClearTrigger();
        return true;
    }

    internal bool CanReachDoor()
    {
        if(Dead||Inside||Gliding||Rider.OnDeck||Riding||!Man.Grounded||
            Friendly is not {Active:true,Manual:false,Side:1})return false;
        var crew=Friendly;
        return DistanceSquared(Feet,crew.Tank.State.Feet)<225&&
            TankAccess.TryBoard(crew.Tank,crew.Gate,crew.Lane,Feet,Man.Height,.303f,out _);
    }

    internal bool TryDismount()
    {
        if(!Riding||!Friendly.Door(Man.Height,.303f,out var step))return false;
        float yaw=Atan2(step.Outward.X,step.Outward.Z)*180/PI;
        if(!Deploy(step.Feet,yaw))return false;
        Friendly.Release();
        Riding=false;
        Man.ClearTrigger();
        return true;
    }
}
