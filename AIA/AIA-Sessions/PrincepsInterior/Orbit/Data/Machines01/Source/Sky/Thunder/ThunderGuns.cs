using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

// A single current contact. Both weapon families inherit the observer,
// ammunition and line checks of the other aircraft. Actual forward tubes
// alternate, with only a small convergence angle permitted at discharge.
internal sealed class ThunderGuns
{
    readonly Magazine cannon=new(48,12,2.44f);
    readonly Magazine laser=new(6,3.6f,4.6f);
    internal int Cannon=>cannon.Left;
    internal int Laser=>laser.Left;
    internal int Triggered=>cannon.Count+laser.Count;
    internal float Kick {get;private set;}
    internal int Contact {get;private set;}=-1;
    internal int Passes {get;private set;}
    int chosen,rounds;
    float follow,delay;

    internal static Vector3 Tube(int weapon,int count)
    {
        // Side and height are the six real donor sockets. Forward reaches
        // 45 mm beyond each measured tube, including the tapered lascannons.
        float x=(count&1)==0 ? -.719887f : .7028567f;
        if(weapon==1)return new(x,.6032896f,5.0810366f);
        return (count&2)==0 ? new(x,-.037043f,5.7432519f) : new(x,-.4882722f,5.5256894f);
    }

    internal void Clear()
    {
        cannon.Reset(); laser.Reset();
        Contact=-1;
        chosen=rounds=0;
        follow=Kick=0;
        delay=1.5f;
    }

    void Break(float seconds)
    {
        Contact=-1;
        delay=Max(delay,seconds);
        follow=0;
        rounds=0;
    }

    internal bool Follow(float dt,in Aircraft pose,MarkedTarget? fresh,int slot,ShotWorld gate,out Vector3 line)
    {
        Kick=Max(0,Kick-dt*5);
        cannon.Tick(dt,false);
        laser.Tick(dt,false);
        delay=Max(0,delay-dt);
        line=Zero;
        if(delay>0 || fresh is not { Valid:true } target || slot is not (0 or 1))
        {
            Break(rounds!=0?6.25f:0);
            return false;
        }
        var tip=pose.Feet+Transform(Tube(slot,slot==1?laser.Count:cannon.Count),pose.Rotation);
        var delta=target.Point-tip;
        if(!ShotWorld.InRange(tip,target.Point,gate.Caps.For(slot),0)||delta.LengthSquared()<45*45||
           Dot(Normalize(delta),Transform(UnitZ,pose.Rotation))<.831f)
        {
            Break(rounds!=0?6.25f:0);
            return false;
        }
        if(Contact!=target.Key || chosen!=slot)
        {
            if(rounds!=0){Break(6.25f);return false;}
            Contact=target.Key;
            follow=0;
            chosen=slot;
        }
        follow+=dt;
        if(follow>=2.85f)
        {
            Break(rounds!=0?6.25f:2.8f);
            return false;
        }
        // Airframe steering anticipates a moving contact. The weapon uses
        // only its freshly observed position when the trigger is checked.
        line=Normalize(delta+target.Velocity*Min(.34f,delta.Length()*.0014f));
        return true;
    }

    internal void Veto()=>Break(rounds!=0?6.25f:0);

    internal void Trigger(ShotWorld gate,Aircraft pose,MarkedTarget fresh)
    {
        if(Contact!=fresh.Key || follow<.21f || !fresh.Valid)return;
        bool strong=chosen==1;
        var bank=strong?laser:cannon;
        if(bank.Left<=0||bank.ReadyIn>.00001f)return;
        var tip=pose.Feet+Transform(Tube(chosen,bank.Count),pose.Rotation);
        var delta=fresh.Point-tip;
        if(!ShotWorld.InRange(tip,fresh.Point,gate.Caps.For(chosen),0)||delta.LengthSquared()<45*45)return;
        var aim=Normalize(delta);
        if(Dot(aim,Transform(UnitZ,pose.Rotation))<.999388f)return; // 2 degrees
        float yaw=Yaw(aim),pitch=Asin(Math.Clamp(aim.Y,-1,1));
        if(Abs(pitch)>.7f)return;
        int mount=strong?((bank.Count&1)==0?1:2):0;
        var look=new AirSight(pose,yaw,pitch,pose.Feet.Y,tip,tip,128,false,mount,
            GunDamage:20,PodDamage:85,PodRadius:0);
        var ask=new Command(Orders.Manual,default,new FlightStick(Fire:!strong,Secondary:strong),0,true);
        var axis=Forward(yaw)*Cos(pitch)+UnitY*Sin(pitch);
        if(strong)axis=Normalize(tip+axis*128-tip);
        var release=new Discharge(mount,chosen,tip,axis,strong?85:20,0);
        int before=gate.Allowed;
        gate.Begin(false,fresh);
        try
        {
            var result=gate.Screen(look,ask,0).Input;
            if(!(strong?result.Secondary:result.Fire))
            {
                Break(6.25f);
                return;
            }
            if(!bank.Consume())return;
            gate.Fire(release);
            if(gate.Allowed==before){Break(6.25f);return;}
            if(rounds++==0)Passes++;
            Kick=strong?1:.33f;
            if(rounds>=(strong?1:4))Break(6.25f);
        }
        finally {gate.End();}
    }
}
