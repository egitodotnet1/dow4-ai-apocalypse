using System;
using System.Numerics;
using Princeps.Sunreach;
using Princeps.Field;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Transit;

internal enum Region { Ground, Cabin, Ramp, Deck, Falling, Canopy, Seat, Armour }
internal enum Handle { None, Pilot, Leave, Pack, Hatch, Chute, Shuttle, Embark, Dismount }

// One soldier, one kit, three coordinate systems. Entering either end of a
// lowered ramp is a change of basis at the point actually reached by the feet.
internal sealed partial class Journey
{
    internal readonly Ferry Ferry;
    internal readonly Traffic World;
    internal readonly Motor Rider;
    internal Runner Man=>Rider.Pilot;
    internal Sand Dirt=>World.Land;
    internal District City=>World.City;
    internal Cabin Bay=>Ferry.Hold;
    internal bool Inside=>ReferenceEquals(Rider.Away,Bay);
    internal bool Driving=>Inside&&Ferry.Manual;
    internal bool Gliding=>Man.Suspended;
    internal bool Pack {get;private set;}
    internal bool Dead=>Injury>=100;
    internal float Injury {get;private set;}
    internal void Wound(int healthLost)
    {
        if(healthLost>0)Injury=Min(100,Injury+healthLost);
    }
    internal float Impact {get;private set;}
    internal float LastBreak {get;private set;}
    internal float MaxBreak {get;private set;}
    internal int Transfers {get;private set;}
    internal int Bailouts {get;private set;}
    internal int Touchdowns {get;private set;}
    internal bool InTail=>Inside && Man.Foot.Z<Cabin.Hinge+.49f;
    internal bool InHatch=>Inside && Abs(Man.Foot.X)>Cabin.Threshold-.56f && Abs(Man.Foot.Z)<Cabin.Hatch;
    internal Region Area=>Riding?Region.Armour:Driving?Region.Seat:Gliding?Man.Parachute?Region.Canopy:Region.Falling:
        Rider.OnDeck?Region.Deck:Inside?Man.Foot.Z<Cabin.Hinge?Region.Ramp:Region.Cabin:Region.Ground;
    internal Quaternion Rotation=>Inside?Ferry.Air.Rotation:Rider.OnDeck?City.Frame.Turn:Quaternion.Identity;
    internal Vector3 Origin=>Inside?Ferry.Air.Feet:Rider.OnDeck?City.Frame.Center:Zero;
    internal Vector3 Out(Vector3 local)=>Origin+Transform(local,Rotation);
    internal Vector3 Axis(Vector3 local)=>Transform(local,Rotation);
    internal Vector3 Feet=>Riding?DriverFeet:Out(Man.Foot);
    internal Vector3 In(Vector3 point)=>Transform(point-Origin,Quaternion.Conjugate(Rotation));

    internal Journey(Ferry ferry,Traffic world,Motor rider)
    {
        Ferry=ferry;
        World=world;
        Rider=rider;
    }

    internal bool Deploy(Vector3 p,float yaw)
    {
        if(!Dirt.Ground(p,out float h)||Abs(p.Y-h)>2.2f)return false;
        p.Y=h;
        if(Dirt.Molten(p)||!Dirt.Clearance(p,p,Man.Height,.296f))return false;
        Rider.Transfer(Dirt,p,h,yaw,Zero,false);
        return true;
    }

    internal bool Apron(float back=3)
    {
        var p=Helipad.Out(Ferry.Home,new(0,0,Cabin.Toe-back));
        return Deploy(p,Helipad.Yaw(Ferry.Home.Rotation));
    }

    int NearSeat=>Bay.NearPack(Man.Eye,Man.Forward);

    internal Handle Prompt()
    {
        if(Dead)return Handle.None;
        if(Riding)return Handle.Dismount;
        if(Driving)return Handle.Leave;
        if(CanReachDoor())return Handle.Embark;
        if(Gliding)return Pack&&!Man.Parachute?Handle.Chute:Handle.None;
        if(Inside)
        {
            if(Bay.CanPilot(Man.Foot,Man.Forward,Man.Grounded))return Handle.Pilot;
            if(!Pack&&NearSeat>=0)return Handle.Pack;
            if(!Ferry.Air.Landed&&Abs(Man.Foot.Z)<1.44f&&
               (Abs(Man.Foot.X)>1.45f||Abs(Man.Forward.X)>.66f))return Handle.Hatch;
        }
        else if(!Ferry.Boardable&&!Ferry.Manual&&DistanceSquared(Feet,
                 Helipad.Out(Rider.OnDeck?Ferry.Berth.Now:Ferry.Home,new(0,0,Cabin.Toe)))<6*6)return Handle.Shuttle;
        return Handle.None;
    }

    internal Handle Use()
    {
        Handle intent=Prompt();
        switch(intent)
        {
            case Handle.Pilot:
                Ferry.Pilot(true);
                // A running entry should resume where the player took the seat.
                if(Bay.OpenDeck&&Driving)Man.Interrupt();
                break;
            case Handle.Leave:Ferry.Pilot(false);break;
            case Handle.Pack:Pack=Bay.Take(NearSeat);break;
            case Handle.Hatch:Bay.Door();break;
            case Handle.Chute:Open();break;
            case Handle.Shuttle:Ferry.Call();break;
        }
        return intent;
    }

    internal bool Open()
    {
        if(!Pack||!Man.OpenCanopy())return false;
        Pack=false;
        return true;
    }

    void Record(Vector3 at)
    {
        LastBreak=Distance(at,Feet);
        MaxBreak=Max(MaxBreak,LastBreak);
        Transfers++;
    }

    bool Board()
    {
        if(Gliding || !Man.Grounded || !Ferry.Boardable || Rider.OnDeck!=Ferry.High)return false;
        Vector3 old=Feet;
        Vector3 next=Ferry.In(old);
        // The toe occupies both supports. Enter only after travelling into it. A
        // high render rate can otherwise sample the same shared lip twice on exit.
        var entering=Transform(Man.Speed,Quaternion.Conjugate(Ferry.Air.Rotation)*Rotation);
        if(next.Z<Cabin.Toe+.002f || entering.Z<=.015f ||
           !Ferry.IntersectsEntry(next) || !Bay.Ground(next,out float floor) ||
           !Bay.Room(next,.405f,Man.Height))return false;
        var change=Quaternion.Conjugate(Ferry.Air.Rotation)*Rotation;
        Vector3 v=entering;
        Rider.Transfer(Bay,next,floor,Man.Heading+Helipad.Yaw(change),v,false);
        Record(old);
        return true;
    }

    bool Alight()
    {
        if(!Ferry.Boardable || Man.Foot.Z>Cabin.Toe-.032f)return false;
        var old=Feet;
        Vector3 p=old;
        Quaternion change=Rotation;
        ISupport area=Dirt;
        float floor;
        if(Ferry.High)
        {
            area=null;
            p=City.Frame.Recover(old);
            change=Quaternion.Conjugate(City.Frame.Turn)*change;
            var q=p/Footways.Scale;
            int id=City.Map.Near(Footways.Pixel(q.X),Footways.Pixel(q.Z),q.Y,.241f);
            if(id==0 || !City.Map[id].Able(Man.Height))return false;
            floor=City.Map.Ground(q,id)*Footways.Scale;
        }
        else if(!Dirt.Ground(p,out floor))return false;
        if(Abs(floor-p.Y)>.21f && !Man.Grounded && p.Y<floor)return false;
        Rider.Transfer(area,p,floor,Man.Heading+Helipad.Yaw(change),Transform(Man.Speed+UnitY*Man.Rise,change),!Man.Grounded);
        Record(old);
        return true;
    }

    void JumpClear()
    {
        Vector3 point=Feet;
        float yaw=Man.Heading+Helipad.Yaw(Rotation);
        Vector3 speed=Ferry.Air.Velocity+Axis(Man.Speed+UnitY*Man.Rise);
        float floor=Dirt.Footing(point,.05f);
        Rider.Transfer(Dirt,point,floor,yaw,speed,true);
        Man.FreeDrop(speed,yaw,floor,point);
        Bailouts++;
        Record(point);
    }

    void Hurt(float speed)
    {
        Impact=speed;
        Injury=Min(100,Injury+Max(0,speed-12.8f)*10);
    }

    bool TouchDeck(Vector3 before)
    {
        var after=City.Frame.Recover(Feet);
        if(after.Y>186 || before.Y<103||Abs(after.X)>68||Abs(after.Z)>61||after.Y>=before.Y)return false;
        var d=after-before;
        float length=d.Length();
        var axis=d/length;
        float at=City.Hull.Trace(before,axis,length+.015f,0);
        if(at>=length+.014f)return false;
        Vector3 p=before+at*axis;
        int site=City.Map.Snap(p/Footways.Scale,.15f,Man.Height);
        if(site==0 || Rider.Priest.Gap(p)<0){Injury=100;return true;}
        var pos=City.Map[site].Position*Footways.Scale;
        Hurt(Max(0,-Man.Rise));
        var heading=Man.Heading-Helipad.Yaw(City.Frame.Turn);
        Rider.Transfer(null,pos,pos.Y,heading,Zero,false);
        Touchdowns++;
        return true;
    }

    internal void Walk(float dt,Input input,bool action=false,double heat=0,bool advanceCrew=true)
    {
        if(dt<=0||dt>.4f||!float.IsFinite(dt)||Dead)return;
        bool seated=Driving;
        if(action)Use();
        if(Gliding)
        {
            if(input.Jump)Open();
            input=input with{Jump=false,JumpHeld=false,Dash=false,Sprint=false,Low=false};
        }
        if(Driving||seated)input=default;
        var start=Gliding?City.Frame.Recover(Feet):Zero;
        int touched=Man.Landings;
        Rider.Advance(dt,input,heat,advanceCrew);
        if(Inside)
        {
            if(!Alight() && Bay.DoorClear && Abs(Man.Foot.X)>Cabin.Threshold+.154f && !Ferry.Air.Landed)
                JumpClear();
            return;
        }
        if(touched!=Man.Landings)Hurt(Man.LastTouchdown);
        if(Gliding)
        {
            if(TouchDeck(start))return;
            if(Man.Grounded){Man.Fold();Touchdowns++;}
            if(Feet.Y< -65)Injury=100;
        }
        if(!Rider.OnDeck&&Man.Grounded&&Dirt.Molten(Feet))Injury=100;
        if(!Gliding && !Dead)Board();
    }
}
