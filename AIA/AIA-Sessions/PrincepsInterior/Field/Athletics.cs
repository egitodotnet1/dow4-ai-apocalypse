using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Physical settings in metres and seconds. See Evidence/Witchfire01.json for the installed numeric defaults.
// The augmented moveset takes the player attribute values. Other bodies keep their own mass and stamina.
public readonly record struct Athletics(float Slow,float Duck,float DashLength,float DashTime,int Jumps,
    float Hold,float Step,float Stamina,float JumpCost,float ExtraCost,float DashCost,float SlideCost,
    float SprintCost,float Delay,float Recharge,float FloorAngle)
{
    public static Athletics For(FrameClass kind)=>kind switch
    {
        FrameClass.Augmented=>new(Footwork.Slow,Footwork.Crouch,Footwork.DashLength,Footwork.DashDuration,
            Footwork.Jumps,Footwork.Hold,Footwork.Step,100,Footwork.JumpCost,Footwork.ExtraCost,Footwork.DashCost,
            Footwork.SlideCost,Footwork.SprintCost,Footwork.Delay,Footwork.Recharge,Footwork.FloorAngle),
        FrameClass.Human=>new(2.25f,1.82f,2.32f,.24f,1,.06f,.35f,90,14,0,32,17,6,1.1f,38,47),
        FrameClass.Marine=>new(2.28f,1.95f,3.14f,.28f,1,.075f,.51f,135,20,0,38,22,5,1.3f,46,49),
        _=>throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

public sealed partial class Runner
{
    public Athletics Limits {get;private set;}=Athletics.For(FrameClass.Augmented);
    public float Stamina {get;private set;}=100;
    public int Dashes {get;private set;}
    public int AirJumps {get;private set;}
    public int AirCount {get;private set;}
    public float JumpLock {get;private set;}
    public bool Dodging=>burst>0;
    public bool Spent=>Stamina<=.0001f;
    public Vector3 DashHeading {get;private set;}
    public float DuckDepth=>Body==FrameClass.Augmented?1.646f-Footwork.CrouchEye:.52f;
    public float DashWeight=>Math.Clamp(MathF.Sin(MathF.PI*burst/Limits.DashTime),0,1);
    public float Exhaustion=>Math.Clamp(-Stamina/50,0,1);
    float burst,pendingDash,recover,lockout,altitude;
    bool dashHeld;
    void Adapt(FrameClass kind)
    {
        float fraction=Stamina/Limits.Stamina;
        Limits=Athletics.For(kind);
        Stamina=Math.Clamp(fraction*Limits.Stamina,Footwork.StaminaMin,Limits.Stamina);
        AirCount=0;JumpLock=0;burst=pendingDash=0;
    }

    bool Spend(float amount)
    {
        if(amount<=0) return true;
        if(Spent || Stamina-amount<Footwork.StaminaMin-.0001f) return false;
        Stamina=Math.Max(Footwork.StaminaMin,Stamina-amount);
        recover=Limits.Delay;
        return true;
    }

    bool winded;
    bool CanSprint(float dt)
    {
        if(Spent) winded=true;
        if(winded && Stamina<Limits.Stamina*.25f) return false;
        winded=false;
        return !Grounded || Spend(Limits.SprintCost*dt);
    }

    void Recovery(float dt)
    {
        recover=Math.Max(0,recover-dt);
        lockout=Math.Max(0,lockout-dt);
        if(recover<=0 && !Dodging && !Climbing && skid<=0 && Grounded)
            Stamina=Math.Min(Limits.Stamina,Stamina+Limits.Recharge*dt);
    }

    void DashButton(bool pressed)
    {
        if(pressed && !dashHeld && buffer<=0 && lockout<=0 && (Grounded || !Footwork.DashOnGround) &&
           !Climbing && !Loading)pendingDash=Footwork.DashWindow;
        dashHeld=pressed;
    }
    bool Burst(Vector3 wish,float dt)
    {
        if(pendingDash>0 && Grounded && !Climbing && !Loading && lockout<=0 && !Dodging)
        {
            pendingDash=0;
            if(Spend(Limits.DashCost))
            {
                DashHeading=wish.LengthSquared()<.01f?Transform(UnitZ,Facing):Normalize(wish);
                burst=Limits.DashTime;
                Dashes++;
                lockout=burst+.19f;
                skid=trigger=buffer=0;
            }
        }
        pendingDash=Math.Max(0,pendingDash-dt);
        if(!Dodging) return false;
        var start=Foot;
        float a=1-burst/Limits.DashTime;
        float next=Math.Max(0,burst-dt);
        if(next<.00001f) next=0;
        float b=1-next/Limits.DashTime;
        float distance=Limits.DashLength*(Ease(b)-Ease(a));
        int parts=Math.Max(1,(int)MathF.Ceiling(distance/.055f));
        bool hit=false;
        for(int i=0;i<parts;i++) if(!Try(DashHeading*(distance/parts))) { hit=true;break; }
        float shifted=Distance(start,Foot);
        if(!sharedFloor.HasValue) Odometer+=shifted;
        burst=hit?0:next;
        Aim=Approach(Aim,0,dt*13);
        Run=Approach(Run,0,dt*12);
        Speed=hit?Zero:DashHeading*(burst>0?shifted/dt:Math.Min(wish.Length(),1)*gait.Walk);
        Sway=Approach(Sway,0,dt*13);
        return true;
    }

    bool TakeOff()
    {
        bool extra=!Grounded && edgeJump<=0;
        if(extra && (AirCount==0 || AirCount>=Limits.Jumps || altitude<.09f)) return false;
        if(!Spend(extra?Limits.ExtraCost:Limits.JumpCost)) return false;
        if(!extra) AirCount=0;else AirJumps++;
        ++AirCount;
        edgeJump=0;JumpLock=Limits.Hold;
        altitude=0;
        vertical=gait.JumpSpeed;
        Grounded=false;
        buffer=skid=0;
        Jumps++;
        return true;
    }

    void Freefall(float dt,bool held)
    {
        altitude+=dt;
        if(!held) JumpLock=0;
        float hang=Math.Min(dt,JumpLock);
        JumpLock-=hang;
        float fall=dt-hang;
        var delta=vertical*dt-Gravity*fall*fall*.5f;
        vertical-=Gravity*fall;
        if(delta>0)
        {
            float height=(1.82f-DuckDepth*Crouch)*BodyScale;
            float room=field.Reach(Foot+UnitY*(height-.12f),UnitY,delta+.026f,.094f)-.026f;
            if(room<delta-.0001f)
            {
                delta=Math.Max(0,room);
                vertical=0;
                JumpLock=0;
            }
        }
        Foot+=UnitY*delta;
        if(Foot.Y<=Floor)
        {
            Grounded=true;
            Foot=new(Foot.X,Floor,Foot.Z);
            impact=2.18f*Math.Clamp(-vertical/Launch,0,1);
            vertical=0;edgeJump=0;JumpLock=0;AirCount=0;altitude=0;
            Landings++;
        }
    }
}
