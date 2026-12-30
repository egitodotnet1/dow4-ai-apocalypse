using System;
using System.Numerics;
using Princeps.Transit;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

internal sealed partial class Boarders
{
    internal bool DropZone(Marine m,Vector3 centre,float extra)
    {
        if(m==null||m.Player||m.Alive||m.Ready>Time||Match.Result!=Outcome.Open)return false;
        int cell=Locate(centre);
        return cell>0&&Routes.Fit[cell]==255&&float.IsFinite(Routes.Range(m.Berth,cell))&&
            Routes.Floor[cell].Able(m.Height)&&Open(m,centre,extra);
    }

    internal bool Boots(Marine m,in DropFlight flight,Vector3 at,float facing,int damage,float step)
    {
        if(m.NextLife!=flight.Life||!DropZone(m,at,.08f)||damage>=m.Full)return false;
        int cell=Locate(at);
        // Keep the measured point of contact. The cell is a path reference,
        // not a new spawn, and may be several centimetres from the boots.
        if(Abs(Routes.Floor[cell].Level*Footways.Scale-at.Y)>.085f)return false;
        m.Join(cell,at,Time,0);
        m.LandedAt=Time;
        // Feet contact at the end of the present aircraft substep. The
        // squad still resolves orders on its own fixed combat clock.
        m.ContactClock=VisualTime+step;
        m.Facing=facing;
        m.Look=Transform(UnitZ,Quaternion.CreateFromAxisAngle(UnitY,facing));
        m.Health-=damage;
        if(damage>0)m.LastHit=Time;
        m.Cool=m.Side>0?.38f:.61f;
        return true;
    }
}

internal sealed partial class Airlift
{
    internal Marine InAir {get;private set;}
    internal float ApproachSeconds=>InAir==null?float.PositiveInfinity:
        Max(0,previousFoot.Y-Plan.Local.Y)/Max(.2f,flight.Down+goal.Velocity.Y);
    internal ref readonly DropFlight Jump=>ref flight;
    internal int Landed,Chutes,Lost,LandingDamage,Scans,Brushed,Snagged;
    internal float WorstMiss,Hardest,TouchGap,WindTime;
    internal Vector3 LastLanding,FaultSpot;
    internal int WoundsInAir {get;private set;}
    internal int JumpHealth=>InAir==null?0:InAir.Full-WoundsInAir;
    internal int AirCasualties {get;private set;}

    // The passenger has left the manifest but does not own a walk cell
    // until impact. Hold injuries here, without spawning a second soldier.
    internal int InFlightHit(long life,int firingSide,int points,bool witnessed)
    {
        var m=InAir;
        if(!witnessed||firingSide!=-Side||points<=0||m==null||m.Alive||
           flight.Life!=life||life!=m.NextLife||Field.Match.Result!=Outcome.Open)return 0;
        int harm=Math.Min(points,JumpHealth);
        WoundsInAir+=harm;
        if(JumpHealth==0)
        {
            AirCasualties++;
            Lose("intercepted",previousFoot);
        }
        return harm;
    }
    internal string LastFault;
    internal Func<Marine,Vector3,Vector3,bool> DropLane {get;set;}
    DropFlight flight;
    Vector3 previousFoot;

    bool LimbClear(Vector3 a,Vector3 b,float radius)
    {
        var delta=b-a;
        float distance=delta.Length();
        if(distance<.00001f)return true;
        Scans++;
        return Field.Shell.Trace(a,delta/distance,distance,radius)>=distance-.0005f;
    }

    // Use the same height, bank, risers and canopy panels as the render rig.
    // Interpolate all swept paths in the deck's local moving frame.
    internal Quaternion JumpOrientation {get;private set;}=Quaternion.Identity;
    internal Suspension Suspension {get;private set;}
    Suspension priorCloth;
    Quaternion priorDeck;
    bool Overhead(Vector3 start,Vector3 end)
    {
        if(!flight.Canopy)return true;
        var form=Suspension;
        var left=Quaternion.Conjugate(priorDeck);
        var right=Quaternion.Conjugate(deck.Rotation);
        Vector3 Prior(Vector3 v)=>start+Transform(priorCloth.Point(v),left);
        Vector3 Next(Vector3 v)=>end+Transform(form.Point(v),right);
        for(int i=0;i<Rigging.Gores;i++)
        {
            var skirt=Rigging.Dome(i,1,0);
            var tether=new Vector3(skirt.X>=0?.365f:-.365f,.605f,skirt.Z>=0?.102f:-.184f);
            if(!LimbClear(Prior(skirt),Next(skirt),.05f)||
               !LimbClear(Next(tether),Next(skirt),.032f))return false;
            Vector3 prev=Next(skirt);
            for(int ring=3;ring>=0;ring--)
            {
                var a=Rigging.Dome(i,ring*.25f,.5f);
                var b=Next(a);
                if(!LimbClear(Prior(a),b,.14f)||!LimbClear(prev,b,.12f))return false;
                prev=b;
            }
        }
        return true;
    }

    void LaunchPose()
    {
        var q=Ship.Air.Rotation*Quaternion.CreateFromAxisAngle(UnitY,Plan.Hatch*PI*.5f);
        JumpOrientation=Quaternion.Normalize(q);
        WoundsInAir=0;
        priorDeck=deck.Rotation;
        priorCloth=Suspension=new(InAir.Height,0,0,JumpOrientation,flight.Velocity);
    }

    void Fall(float dt)
    {
        var unit=InAir;
        bool wasOpen=flight.Canopy;
        priorCloth=Suspension;
        var prior=flight.Feet;
        if(!flight.Step(dt,goal,DropFlight.Breeze)){Lose("invalid step",previousFoot);return;}
        if(!wasOpen&&flight.Canopy)Chutes++;
        WindTime+=dt;
        var now=Helipad.In(deck,flight.Feet);
        var before=previousFoot;
        previousFoot=now;
        var delta=now-before;
        float distance=delta.Length();
        // Carry launch attitude into free fall. The deck may keep turning.
        var facing=deck.Rotation*Quaternion.CreateFromAxisAngle(UnitY,Plan.Hatch*PI*.5f);
        JumpOrientation=Quaternion.Normalize(Quaternion.Slerp(JumpOrientation,facing,1-Exp(-4.3f*dt)));
        Suspension=new(unit.Height,flight.Inflation,flight.Age,JumpOrientation,flight.Velocity);
        if(!Overhead(before,now)){Snagged++;Lose("canopy",now);return;}
        priorDeck=deck.Rotation;
        if(DropLane?.Invoke(unit,prior,flight.Feet)==false){Lose("aircraft",now);return;}
        if(flight.Age>12||now.Y<Plan.Local.Y-5){Lose("missed deck",now);return;}
        if(distance<1e-6f)return;
        var axis=delta/distance;
        Scans++;
        float touch=Field.Shell.Trace(before,axis,distance+.003f,0);
        bool landed=touch<distance+.0029f&&delta.Y<0;
        var to=landed?before+axis*touch:now;
        float r=unit.Radius;
        for(int k=0;k<=4;k++)
        {
            var limb=UnitY*(r+.073f+(unit.Height-2*r-.073f)*(.25f*k));
            if(!LimbClear(before+limb,to+limb,r))
            {
                Brushed++;
                Lose("body",to);
                return;
            }
        }
        if(!landed)return;
        int cost=(int)Round(DropFlight.Cost(Max(0,-delta.Y/dt)));
        if(cost>=JumpHealth&&WoundsInAir>0)
        {
            AirCasualties++;
            LandingDamage+=JumpHealth;
            Lose("wounded on landing",to);
            return;
        }
        if(!Field.Boots(unit,flight,to,Plan.Hatch*PI*.5f,cost+WoundsInAir,dt))
        {
            Lose("touchdown",to);
            return;
        }
        Hardest=Max(Hardest,cost);
        LandingDamage+=cost;
        LastLanding=to;
        WorstMiss=Max(WorstMiss,Distance(to,Plan.Local));
        TouchGap=Max(TouchGap,Distance(unit.Feet,to));
        Plan.Clear(flight.Life);
        InAir=null;
        Delivered++;
        Landed++;
        Advise?.Invoke("landed",this,unit);
    }

    void Lose(string fault,Vector3 at)
    {
        var m=InAir;
        LastFault=fault;FaultSpot=at;
        Lost++;
        if(!m.Alive&&Field.Match.Result==Outcome.Open)
        {
            m.MissedLanding(flight.Life);
            m.Downs++;
            m.Ready=Field.Time+Field.Match.Reinforce(Side);
            Field.Match.Loss(Side);
        }
        Plan.Clear(flight.Life);
        InAir=null;
        Advise?.Invoke("lost",this,m);
        Cancel();
    }
}
