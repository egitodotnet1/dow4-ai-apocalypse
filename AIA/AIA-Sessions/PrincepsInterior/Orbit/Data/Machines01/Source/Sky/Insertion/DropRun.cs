using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

public readonly record struct Jumper(long Life,long Section,int Side,Vector3 Foot,Vector3 Run,
    bool Able,bool Pack);

// One invitation for the named members of one embarked section. This
// never asks the passenger list to spawn, reset or replace anybody.
public sealed class DropRun
{
    public const float Steady=.48f;
    public int Side {get;}
    public long Section {get;}
    public int Hatch=>-Side;
    public float Height {get;}
    public float Floor=>Side>0?2.39f:1;
    public float Lip=>Side>0?3.45f:4.96f;
    public Vector3 Exit=>new(Hatch*Lip,Floor,0);
    public Vector3 Jog=>new(Hatch*5.57f,0,0);
    public Vector3 Local=>Side>0?new(23.4f,128.04f,20.4f):new(-46.8f,113.118f,-8.4f);
    public Vector3 Station=>Local+UnitY*(Height-Floor)+UnitX*(Side*Offset);
    public float Offset=>Side>0?12.5f:Lip+5.57f*(1-Exp(-.33f*Sqrt(2*Height/DropFlight.Gravity)))/.33f;
    public bool Closed {get;private set;}
    public long Busy {get;private set;}
    public int Released {get;private set;}
    public int Pending=>Closed?0:manifest.Length-Released;
    public bool Ready {get;private set;}
    public float Calm {get;private set;}
    public float Gap {get;private set;}
    public float Drift {get;private set;}
    readonly long[] manifest;
    bool sample;
    int used;
    double at,quiet;
    Aircraft craft;

    public DropRun(int side,long section,ReadOnlySpan<long> lives,float height=0)
    {
        if(side is not (-1 or 1))throw new ArgumentOutOfRangeException(nameof(side));
        if(section==0)throw new ArgumentOutOfRangeException(nameof(section));
        if(lives.Length is <1 or >4)throw new ArgumentOutOfRangeException(nameof(lives));
        for(int i=0;i<lives.Length;i++)
            if(lives[i]==0||lives[..i].Contains(lives[i]))throw new ArgumentException("Invalid manifest");
        Side=side;
        Section=section;
        manifest=lives.ToArray();
        Height=height==0?(side>0?37:13.5f):height;
        if(!(side>0?Height>=33&&Height<=42:Height>=12&&Height<=18))
            throw new ArgumentOutOfRangeException(nameof(height));
    }

    // The existing Guide aims twelve metres above an approach Dock.
    // Supply the desired skid position in world space, including its velocity.
    // Approach and depart vertically above this station at the host cruise level.
    public static Command Approach(in Dock station,float clearance,bool rampClear)
        =>new(Orders.Approach,station with{Feet=station.Feet-UnitY*12},default,Max(station.Feet.Y,clearance),rampClear);

    public bool Invited(long life)
    {
        int slot=Array.IndexOf(manifest,life);
        return !Closed&&slot>=0&&(used&(1<<slot))==0;
    }
    public void Abort()
    {
        Closed=true;
        Stop();
    }
    public bool Clear(long life)
    {
        if(life==0||life!=Busy)return false;
        Busy=0;
        Stop();
        return true;
    }
    void Stop()
    {
        sample=Ready=false;
        Calm=0;
    }

    // station is Station projected by the latest moving deck. A skipped
    // interval or an obstructed hatch breaks the continuous ready window.
    public bool Sample(double clock,in Aircraft air,in Dock station,float doors,bool clear)
    {
        var shift=air.Feet-station.Feet;
        var velocity=air.Velocity-station.Velocity;
        var nose=Transform(UnitZ,air.Rotation);
        var ahead=Transform(UnitZ,station.Rotation);
        Gap=shift.Length();
        Drift=velocity.Length();
        Ready=false;
        if(!clear||Pending==0||Busy!=0||!(doors>=.94f&&doors<=1.001f)||air.Landed||
            !double.IsFinite(clock)||clock<0||!(Abs(air.Rotation.LengthSquared()-1)<.002f&&
            Abs(station.Rotation.LengthSquared()-1)<.002f&&Gap<.49f&&Drift<.67f&&
            Abs(velocity.Y)<.39f&&Dot(nose,ahead)>.9986f&&Transform(UnitY,air.Rotation).Y>.9992f))
        {
            Stop();
            return false;
        }
        if(!sample||clock<at||clock-at>.135)quiet=clock;
        sample=true;
        craft=air;
        at=clock;
        Calm=(float)(at-quiet);
        Ready=Calm+.000001f>=Steady;
        return Ready;
    }

    // Call only on the sampled tick. Foot and Run are measured in the
    // aircraft's local skid frame. Do not move a waiting passenger to Exit.
    public bool Release(double clock,in Jumper member,bool clear,out DropFlight flight)
    {
        flight=default;
        if(!clear){Stop();return false;}
        if(!Ready||clock!=at||member.Section!=Section||member.Side!=Side||
           !member.Able||Side>0&&!member.Pack||!Invited(member.Life))return false;
        var foot=member.Foot;
        var run=member.Run;
        if(!(foot.X*Hatch>=Lip-.10f&&foot.X*Hatch<=Lip+.42f&&
           Abs(foot.Y-Floor)<.051f&&Abs(foot.Z)<.28f&&
           run.X*Hatch>=4.96f&&run.X*Hatch<=6.18f&&
           Abs(run.Y)<.36f&&Abs(run.Z)<.6f))return false;
        var point=craft.Feet+Transform(foot,craft.Rotation);
        var speed=craft.Velocity+Transform(run,craft.Rotation);
        flight=new(member.Life,Section,Side,point,speed);
        used|=1<<Array.IndexOf(manifest,member.Life);
        Released++;
        Busy=member.Life;
        Stop();
        return true;
    }
}
