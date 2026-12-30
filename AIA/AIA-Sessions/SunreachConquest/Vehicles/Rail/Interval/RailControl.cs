using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// The host resolves each signed site from Safe(+1), Safe(-1) or neither.
// Only four command points exist here. A relay cannot cast a fifth vote.
public readonly record struct RailSites(int A,int B,int C,int D)
{
    public int Owner
    {
        get
        {
            if(A is <-1 or >1 || B is <-1 or >1 || C is <-1 or >1 || D is <-1 or >1)return 0;
            int blue=(A==1?1:0)+(B==1?1:0)+(C==1?1:0)+(D==1?1:0);
            int red=(A==-1?1:0)+(B==-1?1:0)+(C==-1?1:0)+(D==-1?1:0);
            return blue>=3?1:red>=3?-1:0;
        }
    }
}

public enum RailKind { None, Unit, Squad, Armour, Aircraft, Titan }

// Approved must cover the firing side's real sight, a live hostile target,
// an attainable joint solution, an unobstructed shot and friendly clearance.
// A nonzero Key is stable for exactly one life, never a reusable array slot.
public readonly record struct RailTarget(long Key,int Side,RailKind Kind,Vector3 Point,bool Approved);

public readonly record struct RailShot(int Number,int Side,long Key,RailKind Kind,double Time,
    Vector3 Origin,Vector3 Axis,Vector3 Impact)
{
    public float Range=>Distance(Origin,Impact);
    public float FlightTime=>Range/RailControl.Speed;
}

// One instance for the whole battle. Feed the monotone simulation clock.
// Each frame is a fresh authorization. Only a successful Commit consumes
// the shared firing interval, including over changes of crew or allegiance.
// The first legal shot takes one full charge. Each later release is at
// least two minutes and thirty seconds after the previous one.
public sealed class RailControl
{
    public const float Near=109,Far=1000,HalfAngle=25,Windup=4.8f,Period=150,Speed=16000;
    const double ChargeSeconds=4.8;
    static readonly float cone=MathF.Cos(HalfAngle*(MathF.PI/180));
    public int Owner {get;private set;}
    public int Shots {get;private set;}
    public int Cancels {get;private set;}
    public RailTarget Selected {get;private set;}
    public float Cooldown=>(float)Math.Max(0,freeAt-now);
    public float Remaining=>Selected.Key==0?Cooldown:(float)Math.Max(0,dueAt-now);
    public float Charge=>Selected.Key==0||now<=litAt?0:(float)Math.Clamp((now-litAt)/ChargeSeconds,0,1);
    public bool Due=>resolved && Selected.Key!=0 && now>=dueAt && now>=freeAt;

    double now,freeAt,litAt,dueAt;
    Vector3 origin,direction;
    RailTarget best;
    float grade;
    bool collecting,resolved,started,retained;

    void Cancel()
    {
        if(Selected.Key!=0 && now>litAt)Cancels++;
        Selected=default;
        dueAt=0;
        resolved=false;
    }

    static bool Valid(Vector3 p)=>float.IsFinite(p.LengthSquared());
    static bool Axis(Vector3 v)=>MathF.Abs(v.LengthSquared()-1)<=.002f;
    static bool Same(RailTarget a,RailTarget b)
        =>a.Key==b.Key && a.Side==b.Side && a.Kind==b.Kind && a.Key!=0;

    public void Begin(double seconds,RailSites sites,Vector3 muzzle,Vector3 forward,bool playing)
    {
        bool sane=double.IsFinite(seconds) && seconds>=0 && (!started||seconds>=now);
        // On discontinuity a new lock is required. A paused game leaves its
        // clock unchanged. Never consume wall time or an unseen stretch.
        if(collecting || !sane || started && seconds-now>.4)Cancel();
        collecting=resolved=retained=false;
        best=default;
        if(sane){now=seconds;started=true;}
        int side=playing&&sane?sites.Owner:0;
        if(side!=Owner || side==0 || !Valid(muzzle) || !Axis(forward))Cancel();
        Owner=side;
        if(Owner==0 || !Valid(muzzle) || !Axis(forward))return;
        origin=muzzle;
        direction=Normalize(forward);
        grade=float.NegativeInfinity;
        collecting=true;
    }

    bool Eligible(RailTarget value,Vector3 at,Vector3 normal,out float score)
    {
        score=0;
        if(Owner==0 || value.Key==0 || value.Side!=-Owner || !value.Approved ||
           value.Kind is <RailKind.Unit or >RailKind.Titan || !Valid(value.Point))return false;
        Vector3 delta=value.Point-at;
        float length=delta.Length();
        if(!(length>=Near && length<=Far))return false;
        float along=Dot(delta,normal)/length;
        if(!(along>=cone))return false;
        // A heavier threat takes priority on acquisition. Among peers,
        // prefer the centre of travel and a shorter, less exposed shot.
        int priority=value.Kind switch {RailKind.Titan=>4,RailKind.Armour or RailKind.Aircraft=>3,
            RailKind.Squad=>2,_=>1};
        score=priority*4+2*along-length/Far;
        return true;
    }

    public bool Offer(RailTarget target)
    {
        if(!collecting || !Eligible(target,origin,direction,out float score))return false;
        bool keep=Same(target,Selected);
        if(keep || !retained && (score>grade || score==grade && target.Key<best.Key))
        {
            best=target;
            grade=score;
            retained=keep;
        }
        return true;
    }

    public bool Select(out RailTarget target)
    {
        if(collecting)
        {
            collecting=false;
            if(!retained)
            {
                Cancel();
                if(best.Key!=0)
                {
                    litAt=Math.Max(now,freeAt-ChargeSeconds);
                    dueAt=Math.Max(now+ChargeSeconds,freeAt);
                }
            }
            Selected=best;
            resolved=true;
        }
        target=Selected;
        return resolved && target.Key!=0;
    }

    public bool Commit(RailSites sites,RailTarget fresh,Vector3 muzzle,Vector3 axis,
                       bool alignedAndClear,out RailShot shot)
    {
        shot=default;
        if(!Due)return false;
        int confirmed=sites.Owner;
        if(confirmed!=Owner || !Same(fresh,Selected) || !alignedAndClear ||
           !Valid(muzzle) || !Axis(axis) ||
           !Eligible(fresh,muzzle,Normalize(axis),out _) ||
           Cross(fresh.Point-muzzle,Normalize(axis)).LengthSquared()>.25f*.25f)
        {
            Cancel();
            Owner=confirmed;
            return false;
        }
        shot=new(++Shots,Owner,fresh.Key,fresh.Kind,now,muzzle,Normalize(axis),fresh.Point);
        freeAt=now+Period;
        dueAt=0;
        Selected=default;
        resolved=false;
        return true;
    }
}
