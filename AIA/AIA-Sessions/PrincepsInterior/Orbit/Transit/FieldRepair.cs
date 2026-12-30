using System;
using static System.MathF;

namespace Princeps.Transit;

// The permanent shuttles carry real passengers and may hold a borrowed
// squad. Loss of the fighting systems forces a repair at the home apron.
// A pilot retains the flight controls. No riders are destroyed or relocated.
internal sealed partial class Ferry
{
    internal const int FullArmour=620;
    internal int Armour {get;private set;}=FullArmour;
    internal int Disabled {get;private set;}
    internal int Diverted {get;private set;}
    internal int Patched {get;private set;}
    internal bool Refitting=>repair;
    float points;
    bool repair;

    internal int Hit(int amount)
    {
        if(amount<=0||Air.Landed)return 0;
        int loss=Math.Min(Armour,amount);
        if(loss==0)return 0;
        Armour-=loss;
        if(Armour<=0){Disabled++;repair=true;}
        return loss;
    }

    void Service(float dt,ref FlightStick controls)
    {
        if(Armour==FullArmour)return;
        if(Air.Landed&&!High&&Near(Air.Feet,Home.Feet,1))
        {
            points+=dt*69;
            int whole=(int)points;
            points-=whole;
            Armour=Math.Min(FullArmour,Armour+whole);
            if(Armour==FullArmour)
            {
                Patched++;
                repair=false;
                points=0;
            }
        }
        if(!repair)return;
        if(Manual)
        {
            controls=controls with {Fire=false,Secondary=false,Boost=false};
            if(Air.Landed&&!High&&Near(Air.Feet,Home.Feet,1))
                controls=controls with {Lift=0,Forward=0,Strafe=0};
            return;
        }
        // Abort only where the turn and both wingtips clear the moving ship.
        // On short final, land and unload normally before returning to base.
        if(Phase==Voyage.Transit&&ToCity&&!High&&!Air.Landed&&
           Air.Feet.Y>CruiseHeight-2&&FlatRangeSquared(Air.Feet,Berth.Now.Feet)>80*80)
        {
            Diverted++;
            ToCity=false;
        }
    }
}
