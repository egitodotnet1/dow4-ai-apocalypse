using System;
using System.IO;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

public enum FighterPhase { Service, Inbound, Crossing, Turn, Depart }

// Fixed-wing cover enters and departs through the Guard edge. The clock,
// target, loss and physical world are supplied by the match. There is no
// access to unit lists, hidden objectives, cameras or global scene state.
public sealed class ThunderPatrol
{
    public const float OnDuty=140, Refuel=19, Low=296, High=343;
    const float EnterX=-1218,ExitX=-1218,Gravity=14.7f;
    readonly ShotWorld gate;
    readonly ThunderGuns guns=new();
    public ThunderHull Body {get;}
    public Aircraft State {get;private set;}
    public Response Feedback {get;private set;}
    public FighterPhase Phase {get;private set;}
    public bool Present=>Body.Active;
    public bool Ready=>!Present && service<=0;
    public bool Blocked {get;private set;}
    public int Stops {get;private set;}
    public int Sorties {get;private set;}
    public int Returns {get;private set;}
    public int Runs {get;private set;}
    public int Passes=>guns.Passes;
    public int Engaging=>Present?guns.Contact:-1;
    public int Rounds=>guns.Cannon;
    public int Heavy=>guns.Laser;
    public int Shots=>guns.Triggered;
    public float Bank=>bank;
    public float Pitch=>pitch;
    public float Speed=>Present?speed:0;
    public float Duty=>duty;
    public float Service=>service;
    public Vector3 Core=>State.Feet+Transform(ThunderHull.Heart,State.Rotation);
    public Vector3 Axis=>Transform(UnitZ,State.Rotation);
    float speed,yaw,bank,pitch,age,delay,service,duty,side,bypass;
    Vector3 through;

    public ThunderPatrol(ShotWorld gate,Stream kit)
    {
        this.gate=gate??throw new ArgumentNullException(nameof(gate));
        Body=new ThunderHull(kit);
        guns.Clear();
    }

    public void Clear()
    {
        Body.Clear();
        State=default;
        Feedback=default;
        Phase=FighterPhase.Service;
        speed=yaw=bank=pitch=age=delay=duty=side=bypass=0;
        service=0;
        Blocked=false;
        guns.Clear();
    }

    static bool Legal(Vector3 centre,Vector3 drift)=>Sane(centre)&&Sane(drift)&&
        Max(Abs(centre.X),Abs(centre.Z))<940 && drift.LengthSquared()<24*24;

    static Aircraft Build(Vector3 point,float yaw,float pitch,float bank,float speed)
    {
        var q=Quaternion.CreateFromYawPitchRoll(yaw,-pitch,bank);
        return new(point,q,Transform(UnitZ,q)*speed,false);
    }

    bool Arrive(Vector3 centre,Vector3 drift)
    {
        var start=new Vector3(EnterX,322,Math.Clamp(centre.Z+drift.Z*6+(Sorties%2==0?-205:205),-917,917));
        float heading=Yaw(centre+drift*5-start);
        var pose=Build(start,heading,0,0,73);
        var check=pose with{Feet=pose.Feet+pose.Velocity*.32f};
        if(!ThunderHull.Free(gate,pose,check))return false;
        State=pose;
        Body.Set(pose);
        speed=73;
        yaw=heading;
        bank=pitch=duty=age=delay=bypass=0;
        Phase=FighterPhase.Inbound;
        guns.Clear();
        Sorties++;
        return true;
    }

    void PhaseTo(FighterPhase next)
    {
        if(next==Phase)return;
        Phase=next;
        age=0;
    }

    public void Tick(float dt,Vector3 centre,Vector3 drift,bool active,MarkedTarget? visible=null,int weapon=0)
    {
        if(!(dt>0)||!float.IsFinite(dt))return;
        if(gate.Open)throw new InvalidOperationException("Close previous fighter tick");
        Blocked=false;
        dt=Min(dt,.12f);
        bool valid=Legal(centre,drift);
        if(!Present)
        {
            service=Max(0,service-dt);
            if(!active||!valid||service>0||!Arrive(centre,drift))return;
        }
        duty+=dt;
        if(!active||!valid||duty>=OnDuty)PhaseTo(FighterPhase.Depart);
        var observed=Phase==FighterPhase.Depart?null:visible;
        bool pursue=guns.Follow(dt,State,observed,weapon,gate,out var line);
        int n=(int)Ceiling(dt*30);
        float step=dt/n;
        for(int i=0;i<n;i++)
        {
            float back=dt-(i+1)*step;
            var place=valid?Flat(centre-drift*back):Zero;
            if(!Advance(step,place,valid?Flat(drift):Zero,pursue,line))break;
        }
        if(!Present)return;
        if(!Blocked&&pursue&&bypass<=0&&Phase!=FighterPhase.Depart && observed is MarkedTarget target)
            guns.Trigger(gate,State,target);
        else if(Blocked||bypass>0)guns.Veto();
        Feedback=new(Math.Clamp(.34f+.0078f*speed+pitch*.27f,0,1),.5f+pitch,bank,.07f+.7f*guns.Kick,Blocked?1:0,false);
    }

    // Aim at a moving crossing, extend past it, then roll back onto the
    // opposite heading. The turn is flown, not evaluated on a fixed spline.
    float Course(Vector3 centre,Vector3 drift,out float cruise)
    {
        var p=State.Feet;
        var approach=Flat(centre-p);
        float range=approach.Length();
        var forward=Forward(yaw);
        var aim=approach+drift*Min(5.5f,range/speed);
        float goal=Yaw(aim);
        if(Phase==FighterPhase.Depart)
        {
            cruise=73;
            var away=new Vector3(-1700,0,Math.Clamp(p.Z,-788,788));
            // Pass the exit from the inside even on a recall immediately
            // after admission. The ship must turn first.
            return Angle(Yaw(away-p)-yaw);
        }
        if(Phase==FighterPhase.Inbound && (range<78 || range<160&&Dot(aim,forward)<=0))
        {
            PhaseTo(FighterPhase.Crossing);
            through=forward;
            Runs++;
        }
        if(Phase==FighterPhase.Crossing)
        {
            if(Dot(-approach,through)<111 && age<4.8f)
            {
                cruise=62;
                return Angle(Yaw(through)-yaw);
            }
            var right=Right(yaw);
            float room=Dot(p,right);
            side=Abs(room)>244?-Sign(room):(Runs%2==0 ? -1 : 1);
            PhaseTo(FighterPhase.Turn);
        }
        float err=Angle(goal-yaw);
        if(Phase==FighterPhase.Turn)
        {
            if(age>.85f && Abs(err)<.41f)PhaseTo(FighterPhase.Inbound);
            else
            {
                cruise=48;
                return side*err<0 && age<4.6f?side*PI:err;
            }
        }
        cruise=Math.Clamp(48+(range-140)*.078f,48,72);
        return err;
    }

    static float Stop(float margin,float rise,float step)
    {
        const float brake=23;
        float h=step*brake*.5f;
        return Max(0,Sqrt(Max(0,h*h+2*brake*(margin-.075f)-2*h*rise))-h);
    }

    bool Advance(float dt,Vector3 centre,Vector3 drift,bool pursue,Vector3 line)
    {
        age+=dt;
        var pos=State.Feet;
        float course=Course(centre,drift,out float cruise);
        bool leaving=Phase==FighterPhase.Depart;
        var heading=Forward(yaw);
        // Keep enough turning room for all four wings and empennage.
        var ahead=pos+heading*211;
        bool edge=Max(Abs(ahead.X),Abs(ahead.Z))>1148&&
            !(leaving&&heading.X<-.5f&&Abs(ahead.Z)<1150);
        if(edge)
        {
            course=Angle(Yaw(-pos)-yaw);
            cruise=46;
        }
        float target=leaving?332:303;
        float demand=Math.Clamp((target-pos.Y)*.026f,-.17f,.24f);
        if(pursue&&!edge&&!leaving)
        {
            course=Angle(Yaw(line)-yaw);
            demand=Math.Clamp(Asin(Math.Clamp(line.Y,-1,1)),-.39f,.32f);
        }
        delay-=dt;
        bypass=Max(0,bypass-dt);
        if(delay<=0)
        {
            float distance=Max(62,speed*1.25f);
            float sight=gate.Sweep(pos,Axis,distance,9.45f);
            if(!float.IsFinite(sight)||sight<distance-.001f)bypass=1.65f;
            delay=.09f;
        }
        if(bypass>0){demand=.49f;cruise=47;}
        float nextSpeed=Change(speed,cruise,dt*(speed>cruise?12:8));
        float wantRate=Math.Clamp(course*1.65f,-.56f,.56f);
        float targetBank=Math.Clamp(-Atan(wantRate*nextSpeed/Gravity),-1.073f,1.073f);
        float nextBank=Change(bank,targetBank,dt*1.54f);
        float turnRate=-Gravity*Tan(.5f*(bank+nextBank))/nextSpeed;
        float direction=Angle(yaw+turnRate*dt);
        // Bound pitch using the remaining pull-up distance. A fixed-wing
        // attack can run out of altitude and must then miss its shot.
        var mid=(heading*Cos(pitch)+UnitY*Sin(pitch))*speed;
        // Trapezoidal displacement plus the stopping distance of the new
        // vertical speed must fit. Rate-limit in m/s, so changing power and
        // a short frame at the bottom cannot snap the nose up.
        float vy=Change(mid.Y,Sin(demand)*nextSpeed,25*dt);
        float up=Stop(High-pos.Y,mid.Y,dt), down=Stop(pos.Y-Low,-mid.Y,dt);
        float tilt=Asin(Math.Clamp(Math.Clamp(vy,-down,up)/nextSpeed,-.59f,.59f));
        var craft=Build(pos,direction,tilt,nextBank,nextSpeed);
        var dest=pos+(mid+craft.Velocity)*(.5f*dt);
        dest.Y=Math.Clamp(dest.Y,Low,High);
        if(leaving && dest.X<ExitX && craft.Velocity.X<0)
            dest=Lerp(pos,dest,Math.Clamp((ExitX-pos.X)/(dest.X-pos.X),0,1));
        craft=craft with{Feet=dest};
        if(!ThunderHull.Free(gate,State,craft))
        {
            Blocked=true;
            Stops++;
            bypass=1.65f;
            State=State with{Velocity=Zero};
            return false;
        }
        yaw=direction;
        pitch=tilt;
        bank=nextBank;
        speed=nextSpeed;
        State=craft;
        Body.Set(craft);
        if(leaving&&dest.X<=ExitX+.002f&&craft.Velocity.X<0)
        {
            ++Returns;
            Clear();
            service=Refuel;
            return false;
        }
        return true;
    }
}
