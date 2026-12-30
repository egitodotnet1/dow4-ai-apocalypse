using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class Suit
{
    // Boots stay planted as the companion flexes at the hips and braces against the ceiling strap.
    public void Braced(Runner passenger,float roll)
    {
        roll=Math.Clamp(roll,-1,1);
        float yaw=Math.Clamp(passenger.Heading-90,-39,55)*Runner.Rad;
        float nod=-passenger.Pitch*.68f*Runner.Rad;
        float breath=MathF.Sin(1.79f*passenger.Age)*.0028f;
        Animate(passenger);
        var chest=Pose[3].Apply(rest[3])+new Vector3(.016f*roll,breath-.009f*Math.Abs(roll),.006f*roll);
        Pose[3]=Link.Place(rest[3],chest,Quaternion.CreateFromYawPitchRoll(.19f*yaw,.085f,-.042f*roll));
        Pose[5]=Link.Place(rest[5],Pose[3].Apply(rest[5]),
            Quaternion.CreateFromYawPitchRoll(yaw,nod,-.027f*roll));
        RightReach=Chain(10,11,12,Pose[3].Apply(rest[10]),Bay.Wrist,new(.48f,-1,-.39f),Bay.GloveTurn);
        Arm(passenger,false);
        if(Source.Fingers)
        {
            Fingers(passenger,true,1);
            Fingers(passenger,false);
        }
    }
}
