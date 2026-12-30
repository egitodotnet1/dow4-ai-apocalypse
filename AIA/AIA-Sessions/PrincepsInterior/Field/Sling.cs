using System;

namespace Princeps.Field;

// The foreground magazines belong to this character. Native weapons and cooldowns stay in DW4.
public sealed class Sling
{
    public string Spare {get;private set;}
    public bool InHand {get;private set;}
    public string Source=>InHand?Spare:null;
    public bool Loaded=>Spare!=null;
    Weapon primary,reserve;
    int first,second;
    bool issued;
    public void Issue(Runner r)
    {
        if(!Supported(r.Gun))throw new ArgumentException("Unsupported native weapon");
        Reset();
        primary=r.Gun;
        r.SlingDraw(primary,r.Magazine);
        first=r.Rounds;
        issued=true;
    }
    public void Reset()
    {
        Spare=null;InHand=false;issued=false;
        first=second=0;
    }
    public bool Matches(Weapon native)=>issued && Supported(native) && primary==native && (!Loaded || reserve==native);
    public bool Remember(Runner r)
    {
        if(!Matches(r.Gun)) return false;
        if(InHand) second=r.Rounds; else first=r.Rounds;
        return true;
    }
    public bool Resume(Runner r)
    {
        if(!Matches(r.Gun)) return false;
        r.SlingDraw(r.Gun,InHand?second:first);
        return true;
    }
    public bool TakeMatching(Runner r,string id,Weapon kind)
    {
        if(r.Gun!=kind || !Supported(kind) || string.IsNullOrWhiteSpace(id))return false;
        Collect(r,id,kind);
        issued=true;
        return Remember(r);
    }
    public void Collect(Runner r,string id,Weapon kind)
    {
        if(string.IsNullOrEmpty(id) || !Supported(kind))throw new ArgumentException("Unsupported weapon");
        if(!InHand)
        {
            primary=r.Gun;
            first=r.Rounds;
        }
        Spare=id;
        InHand=true;
        reserve=kind;
        r.SlingDraw(reserve,int.MaxValue);
    }
    public static bool Supported(Weapon gun)=>gun is Weapon.Sniper or Weapon.Lasgun or Weapon.Plasma;
    public bool Choose(Runner r,int slot)
    {
        if(!Loaded || slot is not (1 or 2) || (slot==2)==InHand)return false;
        if(InHand)second=r.Rounds;
        else first=r.Rounds;
        InHand=!InHand;
        r.SlingDraw(InHand?reserve:primary,InHand?second:first);
        return true;
    }
}

public sealed partial class Runner
{
    internal void SlingDraw(Weapon kind,int rounds)
    {
        float wait=Loading && Rounds==Magazine?Math.Max(loaded,delay):delay;
        Arm(kind);
        Rounds=Math.Clamp(rounds,0,Magazine);
        Equipped=true;
        Aim=trigger=Kick=kickSpeed=loaded=lowering=Flash=Held=0;
        delay=Math.Max(wait,.18f);
        Release=null;
        Frame(0);
    }
}
