using System;

namespace Princeps.Field;

// A single player with two independent magazines. The old item leaves the frame
// before the new item's grip, chamber and ammunition become active.
public sealed partial class Runner
{
    const int PistolCapacity=8;
    int reserveRifle=Capacity,reservePistol=PistolCapacity;
    Weapon wanted;
    bool emptyStart,changing,oldAim;
    float wheelLock,cutClock;
    int cutSide;
    public bool OriginKit {get;private set;}
    public bool Changing=>changing;
    public bool OnEmpty=>emptyStart;
    public int RifleRounds=>Gun==Weapon.Sniper?Rounds:reserveRifle;
    public int PistolRounds=>Gun==Weapon.Pistol?Rounds:reservePistol;
    public bool Cutting=>cutClock>0;
    public int Strokes {get;private set;}
    public bool StrongCut {get;private set;}
    public bool EdgeContact {get;private set;}
    public int SlashSide=>cutSide;
    public float CutDuration=>StrongCut?.67f:.455f;
    public float CutPhase=>Cutting?Math.Clamp(1-cutClock/CutDuration,0,1):0;
    public int AttackIndex=>Shots+Strokes;
    public void CarryExitus(int pistol=-1)
    {
        if(Gun!=Weapon.Sniper || OriginKit) return;
        reservePistol=pistol<0?PistolCapacity:Math.Clamp(pistol,0,PistolCapacity);
        wanted=Gun;
        OriginKit=true;
        Frame(0);
    }
    static Weapon NextSlot(Weapon from,int wheel)
    {
        // Down from the rifle presents the sidearm. Up presents the knife.
        bool down=wheel<0;
        return from switch
        {
            Weapon.Sniper=>down?Weapon.Pistol:Weapon.Dagger,
            Weapon.Pistol=>down?Weapon.Dagger:Weapon.Sniper,
            _=>down?Weapon.Sniper:Weapon.Pistol
        };
    }

    void DropReload()
    {
        if(Loading)lowering=Reload;
        if(Loading && Rounds==Magazine)delay=Math.Max(delay,loaded);
        loaded=trigger=0;
    }

    void ChangeGrip()
    {
        reserveRifle=RifleRounds;
        reservePistol=PistolRounds;
        Gun=wanted;
        Rounds=Gun switch {Weapon.Sniper=>reserveRifle,Weapon.Pistol=>reservePistol,_=>0};
        emptyStart=false;
        stockSlide=loaded=trigger=Flash=Kick=kickSpeed=lowering=Aim=0;
        delay=0;
        changing=false;
        Equipped=true;
    }

    Input KitInput(Input c,float seconds)
    {
        EdgeContact=false;
        if(!OriginKit)return c;
        wheelLock=Math.Max(0,wheelLock-seconds);
        bool zoom=c.Aim && Gun==Weapon.Sniper && !changing && Equipped;
        bool right=c.Aim && !oldAim;
        oldAim=c.Aim;
        Weapon next=c.Choose switch
        {
            1=>Weapon.Sniper,2=>Weapon.Pistol,3=>Weapon.Dagger,
            _=>c.Wheel!=0 && !zoom && wheelLock<=0?NextSlot(wanted,c.Wheel):wanted
        };
        if(next!=wanted)
        {
            wanted=next;
            wheelLock=.068f;
            DropReload();
            changing=true;
            Equipped=false;
            c=c with {Draw=false};
        }
        if(changing || c.Draw)
        {
            cutClock=0;
            return c with{Wheel=0,Aim=false,Reload=false,Shoot=false,Draw=!changing && c.Draw};
        }
        if(Gun!=Weapon.Dagger)
            return c with{Wheel=zoom?c.Wheel:0};
        if((c.Shoot || right) && Equipped && Held>.97f && !Cutting && !Blocked && !Climbing && !Dodging)
        {
            StrongCut=right;
            cutSide=cutSide==1?-1:1;
            cutClock=CutDuration;
            Strokes++;
        }
        if(Cutting)
        {
            if(!Equipped || Climbing || Dodging)cutClock=0;
            else
            {
                float contact=CutDuration-(StrongCut?.221f:.147f);
                float last=cutClock;
                cutClock=Math.Max(0,cutClock-seconds);
                EdgeContact=last>contact && cutClock<=contact;
            }
        }
        return c with{Wheel=0,Aim=false,Shoot=false,Reload=false,Sprint=c.Sprint && !Cutting};
    }
}
