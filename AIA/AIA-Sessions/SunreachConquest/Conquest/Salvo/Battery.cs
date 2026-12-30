using System;
using System.Numerics;
using Demeisen.F30.Rig;
using static System.Numerics.Vector3;
using static Demeisen.F30.Foundation.Hinge;
namespace Princeps.Sunreach;

// A two-axis solution for this F30's off-centre twin channel. All requested contacts
// are already in the battle frame. The range and error reported here are metres.
internal sealed class Battery
{
    internal const float Rad=MathF.PI/180;
    internal const float Near=109,Far=570,CommandReach=1000;
    internal const float CommandCycle=150;
    internal const float Speed=16000;
    internal const float Cycle=6.86f;
    internal const float Fire=10.7f;
    internal const float Alignment=.237f;
    static readonly Vector3 Pin=new(.41f,3.76f,-52.10f);
    internal readonly record struct Aim(float Yaw,float Elevation,float Reach);
    internal Vector3 Up=>Normalize(Transform(UnitY,city.Route.Spin(city.Route.Model[12].Rotation)));
    internal readonly record struct Ray(Vector3 Origin,Vector3 Axis)
    {
        internal Vector3 At(float length)=>Origin+length*Axis;
        internal float Error(Vector3 p)
        {
            var delta=p-Origin;
            return Dot(Axis,delta)<=0?float.MaxValue:Cross(delta,Axis).Length();
        }
    }
    readonly District city;
    readonly float limit,interval;
    readonly Parade route;
    readonly Pose[] recoil;
    readonly Vector3 hinge,axis;
    readonly Quaternion exit;
    internal int Shots{get;private set;}
    internal float Bearing{get;private set;}
    internal float Pitch{get;private set;}
    internal float Stroke{get;private set;}
    internal float Delay=>(float)Math.Max(0,interval-(city.Clock-then));
    internal float Age=>(float)(city.Clock-then);
    internal Ray Bore{get;private set;}
    internal bool Ready=>Delay==0;
    double then=-1000;

    internal Battery(District field,bool command=false)
    {
        // Keep the original short-range infantry calibration independent of
        // the competitive relay and give the physical gun its own safety stop.
        limit=command?CommandReach:Far;
        interval=command?CommandCycle:Cycle;
        city=field;
        route=field.Route;
        var rig=route.Rig;
        if(rig.Parent(9)!=7||rig.Parent(10)!=9||rig.Parent(11)!=10||rig.Slot("SOCKET_Bore.R")!=12)
            throw new InvalidOperationException("F30 battery bearings");
        recoil=new Pose[rig.Joints];
        rig.Reset(recoil);
        var muzzle=recoil[12];
        exit=muzzle.Rotation;
        hinge=Move(muzzle,Pin);
        axis=Transform(UnitZ,exit);
        if(Distance(muzzle.Position,new Vector3(40.1068f,29.743f,40.7482f))>.004f||axis.Z<.79f)
            throw new InvalidOperationException("Wrong railgun");
        Drive(null,0);
    }

    Vector3 Local(Vector3 target)
    {
        var top=route.Local[7];
        return Transform(city.Frame.Recover(target)/Parade.Scale-top.Position,Quaternion.Conjugate(top.Rotation));
    }

    internal bool Solve(Vector3 target,out Aim goal)
    {
        goal=default;
        Vector3 p=Local(target)-hinge;
        float flat2=p.X*p.X+p.Z*p.Z;
        if(!(flat2>400))return false;
        float forward=MathF.Sqrt(flat2-Pin.X*Pin.X);
        float length=MathF.Sqrt(forward*forward+p.Y*p.Y-Pin.Y*Pin.Y);
        float distance=(length+Pin.Z)*Parade.Scale;
        if(!(distance>=Near && distance<=limit))return false;
        float yaw=MathF.Atan2(p.X,p.Z)+MathF.Asin(Pin.X/MathF.Sqrt(flat2))-MathF.Atan2(axis.X,axis.Z);
        float lift=MathF.Atan2(p.Y,forward)+MathF.Atan2(Pin.Y,length)-MathF.Asin(axis.Y);
        goal=new(MathF.IEEERemainder(yaw/Rad,360),lift/Rad,distance);
        return Fits(goal,limit);
    }

    internal static bool Fits(Aim a,float max=Far)=>a.Reach>=Near&&a.Reach<=max&&Math.Abs(a.Yaw)<=9.25f&&a.Elevation>=1&&a.Elevation<=31.48f;

    static float Slip(float p,float to,float rate,float dt)
    {
        float d=to-p;
        if(Math.Abs(d)<.55f&&Math.Abs(d)<rate*dt)return to;
        float k=rate*dt;
        return p+Math.Clamp(d*(1-MathF.Exp(-15*dt)),-k,k);
    }

    internal void Drive(Aim? target,float dt)
    {
        if(target is Aim a&&!Fits(a,limit))throw new ArgumentOutOfRangeException(nameof(target));
        if(Age>.58f)
        {
            Bearing=Slip(Bearing,target?.Yaw??0,13,dt);
            Pitch=Slip(Pitch,target?.Elevation??9.8f,17.5f,dt);
        }
        var yaw=Quaternion.CreateFromAxisAngle(UnitY,Bearing*Rad);
        float bump=Age<.64f?.182f*MathF.Sin(21*Age)*MathF.Exp(-5*Age):0;
        var rise=Quaternion.Normalize(exit*Quaternion.CreateFromAxisAngle(UnitX,-Rad*(Pitch+bump))*Quaternion.Conjugate(exit));
        var pose=route.Local;
        pose[9]=At(yaw,hinge,hinge);
        pose[10]=At(rise,hinge,hinge);
        Stroke=0;
        if(Age<2.95f)
        {
            // Reuse the calibrated slide, buffers, lock, ejector and six vanes, never
            // the demo reel's target or its unrelated ground impacts.
            route.Rig.Sample(recoil,Fire+Age);
            pose[11]=recoil[11];
            Stroke=-Dot(pose[11].Position,axis);
            for(int i=118;i<=133;i++)pose[i]=recoil[i];
        }
        route.Rig.World(pose,route.Model);
        var current=route.Model[12];
        Bore=new(route.World(current.Position),Normalize(Transform(UnitZ,route.Spin(current.Rotation))));
    }

    // A separate contact check in the battle owns visibility, allegiance and native damage.
    internal bool Aligned(Vector3 target)
        => Ready && Solve(target,out _) && Bore.Error(target)<Alignment;

    internal void Commit(Vector3 target)
    {
        if(!Aligned(target))throw new InvalidOperationException("Missed railgun solution");
        then=city.Clock;
        Shots++;
    }
}
