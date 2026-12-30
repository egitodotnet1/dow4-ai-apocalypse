using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Transit;

// A role for an ordinary long-range weapon. Ready includes the living
// operator, assignment, valid moving support, and freedom from ground combat.
// Loaded covers that same soldier's ammunition, recovery and reload.
public readonly record struct AirOperator(long Life,int Slot,int Side,Vector3 Muzzle,
    Quaternion Rotation,Vector3 Velocity,bool Ready,bool Loaded=true);
public readonly record struct AirMark(long Key,int Side,Vector3 Core,Vector3 Velocity,bool Visible);
public readonly record struct AirShot(AirOperator Shooter,AirMark Mark,Vector3 From,Vector3 Direction,
    float Length,float Speed,double Time)
{
    public float FlightTime=>Length/Speed;
    public Vector3 End=>From+Direction*Length;
}

public interface IAirLine
{
    // Recheck current operator duty, owner, target kind/life, team and sight.
    bool Identify(in AirOperator shooter,in AirMark prior,out AirMark current);
    // The host owns one physical ray, friendly/cover veto, ammunition and
    // the effect on success. The projectile never follows a displaced target.
    bool Fire(in AirShot shot);
}

public sealed class AirGuard
{
    public const float Range=200,Speed=1500;
    public const float Acquire=.21f;
    public long Key {get;private set;}
    public Vector3 Look {get;private set;}
    public float DistanceToMark {get;private set;}
    public int Shots {get;private set;}
    public int Vetoes {get;private set;}
    public float Focus=>Key==0?0:Math.Clamp((float)(now-since)/Acquire,0,1);
    AirOperator man;
    AirMark chosen;
    double now,since,next,blocked;
    long avoid;
    float best;
    bool scan,clock,held;

    static bool Good(Vector3 p)=>float.IsFinite(p.LengthSquared());
    static bool Valid(in AirOperator a)=>a.Ready&&a.Life!=0&&a.Side is 1 or -1&&a.Slot>=0&&
        Good(a.Muzzle)&&Good(a.Velocity)&&Abs(1-a.Rotation.LengthSquared())<=.004f;

    void Forget()
    {
        Key=0;
        Look=default;
        DistanceToMark=0;
        since=0;
    }

    public void Clear()
    {
        Forget();
        chosen=default;
        man=default;
        scan=held=clock=false;
        next=blocked=0;
        avoid=0;
    }

    public void Begin(double time,RailSites sites,AirOperator actor)
    {
        bool valid=double.IsFinite(time)&&time>=0&&(!clock||time>=now);
        bool changed=man.Life!=actor.Life||man.Side!=actor.Side||man.Slot!=actor.Slot;
        if(changed)
        {
            next=blocked=0;
            avoid=0;
        }
        if(changed||scan||!valid||clock&&time-now>.4)Forget();
        scan=valid&&Valid(actor)&&actor.Side==sites.Owner;
        if(!scan)Forget();
        if(valid){now=time;clock=true;}
        man=actor;
        chosen=default;
        held=false;
        best=float.NegativeInfinity;
    }

    // One finite straight tracer in the world frame, independent of the deck
    // once it leaves the barrel. Both the observed point and the intercept
    // must fit the sphere. Moving inward never grants an early shot.
    public static bool Solve(in AirOperator actor,in AirMark mark,out Vector3 direction,out float length)
    {
        direction=default;
        length=0;
        if(!Valid(actor)||!mark.Visible||mark.Key==0||mark.Side!=-actor.Side||
           !Good(mark.Core)||!Good(mark.Velocity))return false;
        var d=mark.Core-actor.Muzzle;
        float p=d.LengthSquared();
        if(!(p>.0001f&&p<=Range*Range))return false;
        double a=Speed*Speed-mark.Velocity.LengthSquared();
        if(!(a>0))return false;
        double b=Dot(d,mark.Velocity);
        float t=(float)((b+Math.Sqrt(b*b+a*p))/a);
        Vector3 fixedEnd=d+t*mark.Velocity;
        float l=fixedEnd.Length();
        if(!(l>.01f&&l<=Range))return false;
        length=l;
        direction=fixedEnd/l;
        return true;
    }

    public bool Offer(AirMark mark)
    {
        if(!scan||mark.Key==avoid&&now<blocked||!Solve(man,mark,out var direction,out _))return false;
        bool keep=mark.Key==Key;
        var d=mark.Core-man.Muzzle;
        float range=d.Length();
        float closing=Dot(man.Velocity-mark.Velocity,d)/range;
        float front=Dot(Transform(UnitZ,man.Rotation),direction);
        float score=2.5f*(1-range/Range)+.34f*front+.5f*Math.Clamp(closing/40,-1,1);
        if(keep||!held&&(score>best||score==best&&mark.Key<chosen.Key))
        {
            chosen=mark;
            best=score;
            held=keep;
        }
        return true;
    }

    static bool Facing(in AirOperator a,Vector3 ray)
    {
        // Marine.Face raises the arms to the sight line. Only yaw is limited
        // by body turning. At the exact zenith there is no unique yaw.
        var front=Transform(UnitZ,a.Rotation);
        front.Y=ray.Y=0;
        if(ray.LengthSquared()<.001f)return true;
        if(front.LengthSquared()<.001f)return false;
        return Dot(ray,front)>.9781476f*Sqrt(front.LengthSquared()*ray.LengthSquared());
    }

    public bool Tick(IAirLine field)
    {
        if(!scan)return false;
        scan=false;
        if(field==null||!Solve(man,chosen,out var lead,out _)){Forget();return false;}
        if(Key!=chosen.Key)since=now;
        Key=chosen.Key;
        Look=lead;
        DistanceToMark=Distance(chosen.Core,man.Muzzle);
        if(now<next||now-since<Acquire||!man.Loaded||!Facing(man,Look))return false;
        if(!field.Identify(man,chosen,out var fresh)||fresh.Key!=Key||
            !Solve(man,fresh,out lead,out var length))
        {
            Forget();
            return false;
        }
        Look=lead;
        DistanceToMark=Distance(fresh.Core,man.Muzzle);
        if(!Facing(man,lead))return false;
        var shot=new AirShot(man,fresh,man.Muzzle,lead,length,Speed,now);
        if(!field.Fire(shot))
        {
            Vetoes++;
            blocked=now+.255;
            avoid=Key;
            Forget();
            return false;
        }
        // A host frame cannot empty the magazine on repeated drawing. The
        // operator's actual burst clock and remaining rounds still prevail.
        next=now+(man.Side>0?.19:.16)-.000001;
        Shots++;
        return true;
    }
}
