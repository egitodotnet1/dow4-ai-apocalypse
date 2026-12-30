using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

// All axes use the shared flight convention. Positive yaw turns the nose right.
// Seat edges, team validation, damage and deciding who may drive belong to the host.
public readonly record struct Drive(
    float Throttle=0,float Turn=0,float MouseYaw=0,float MousePitch=0,
    bool Brake=false,bool Boost=false,bool Fire=false,bool Reload=false,int Weapon=2);

public interface IRoad
{
    bool Passable(float x,float z,float radius);
}

public readonly record struct Tracked(Vector3 Feet,Quaternion Rotation,Vector3 Velocity);

internal readonly record struct RunningGear(
    float HalfGauge,float Contact,float Width,float Rear,float Front,float Crown,
    float Cruise,float Road,float Reverse,float Pull,float Traverse)
{
    internal static readonly RunningGear Guard = new(3.73115f,3.7848f,5.09f,-7.72f,9.03f,7.36f,
        13.7f,18.6f,6.4f,5.95f,44*Rad);
    internal static readonly RunningGear Ork = new(3.06379f,5.58f,4.58f,-10.21f,10.26f,9.83f,
        14.9f,20.3f,7.1f,6.4f,49*Rad);
}

internal static class Chassis
{
    // Six samples fit the bearing plane beneath the two contact strips. Keep a
    // small amount of suspension travel on cross-ruts, reject cliffs and holes.
    internal static bool Settle(in RunningGear gear,Vector3 at,float yaw,IFlightWorld world,
                               out Vector3 feet,out Quaternion turn,out float rough)
    {
        feet=at;
        turn=Quaternion.Identity;
        rough=0;
        Vector3 x=Right(yaw), z=Forward(yaw);
        Vector3 left=at-gear.HalfGauge*x, right=at+gear.HalfGauge*x;
        Vector3 length=gear.Contact*z;
        float a=Airframe.Ground(world,left-length);
        float b=Airframe.Ground(world,right-length);
        float c=Airframe.Ground(world,left+length);
        float d=Airframe.Ground(world,right+length);
        float e=Airframe.Ground(world,left);
        float f=Airframe.Ground(world,right);
        float g=Airframe.Ground(world,at);
        float mean=(a+b+c+d+e+f)/6;
        if (!float.IsFinite(mean+g)) return false;
        float along=(c+d-a-b)*.25f;
        float across=(b+d+f-a-c-e)/6;
        float slope=along/gear.Contact, bank=across/gear.HalfGauge;
        if (slope*slope+bank*bank>.275f) return false;
        float back=Max(a+across,b-across)+along;
        float front=Max(c+across,d-across)-along;
        float mid=Max(e+across,f-across);
        float high=Max(Max(back,front),Max(mid,g-.24f));
        rough=Max(0,high-mean);
        if (rough>.72f || Abs(g-mean)>.91f) return false;
        feet.Y=Max(mean,high-.095f);
        float pitch=Atan(slope);
        turn=Quaternion.CreateFromYawPitchRoll(yaw,-pitch,Atan(bank*Cos(pitch)));
        return true;
    }

    // Perform the sweeps on the full transformation, including a pivot in place.
    // The road mask is independent from clearance against mobile or elevated objects.
    internal static bool Blocked(in RunningGear gear,in Tracked old,Vector3 to,Quaternion turn,
                                IFlightWorld world,bool ork)
    {
        IRoad road=world as IRoad;
        float width=gear.Width;
        for (int side=-1;side<=1;side+=2)
        {
            float x=side*width*.49f;
            float radius=width*.51f;
            for (int row=0;row<4;row++)
            {
                float z=gear.Rear+radius+row*(gear.Front-gear.Rear-2*radius)/3;
                // The leading and trailing track shoes curl upwards outside the
                // bearing strip. Use the end bogies to catch rises and drops.
                float clearance=row is 0 or 3 ? .55f : .245f;
                Vector3 point=new(x,radius+clearance,z);
                Vector3 end=to+Transform(point,turn);
                if (road!=null && !road.Passable(end.X,end.Z,radius)) return true;
                if (Obstructed(world,old.Feet+Transform(point,old.Rotation),end,radius)) return true;
                if (row==0 || row==3)
                {
                    Vector3 edge=to+Transform(new Vector3(side*gear.HalfGauge,0,z),turn);
                    float y=Airframe.Ground(world,edge);
                    if (!float.IsFinite(y) || y<edge.Y-1.25f || y>edge.Y+.84f) return true;
                }
            }
            Vector3 flank=ork ? new(side*2.74f,6.23f,-1.19f) : new(side*5.65f,3.41f,-.35f);
            if (Hit(old,to,turn,flank,ork ? 2.05f : 1.72f,world)) return true;
        }
        Vector3 crown=ork ? new(0,6.8f,-4.1f) : new(1,5.04f,-1.38f);
        return Hit(old,to,turn,crown,gear.Crown-crown.Y,world);
    }

    static bool Hit(in Tracked old,Vector3 to,Quaternion turn,Vector3 p,float r,IFlightWorld world)
        => Obstructed(world,old.Feet+Transform(p,old.Rotation),to+Transform(p,turn),r);

    // Integrate a finite slew exactly, including the fraction of a tick spent at target.
    internal static float Integrate(ref float value,float target,float rate,float dt)
    {
        float time=Min(dt,Abs(target-value)/rate);
        float before=value;
        value=Change(value,target,rate*dt);
        return (before+value)*(.5f*time)+(dt-time)*value;
    }
}
