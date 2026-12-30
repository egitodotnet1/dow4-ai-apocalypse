using System;

namespace Princeps.Sunreach;

// The two displays share only public capture and cycle information.
// No target point, enemy count, squad identity or separate range readout.
internal readonly record struct GunSignal(int Guard,int Orks,int Side,int Step,int Time)
{
    internal static GunSignal Read(Contest fight,CommandGun command)
    {
        if(fight==null||fight.Result!=Outcome.Open||command==null)return default;
        int blue=0,ork=0;
        for(int i=0;i<4;i++)
        {
            int side=CommandGun.Vote(fight.Sites[i]);
            if(side>0)blue++;
            if(side<0)ork++;
        }
        var gate=command.Order;
        int team=blue>=3?1:ork>=3?-1:0;
        if(team==0||team!=gate.Owner)return new(blue,ork,0,1,0);
        if(command.Arm.Age<1.2f)return new(blue,ork,team,5,0);
        if(gate.Charge>0)return new(blue,ork,team,4,(int)Math.Ceiling(gate.Remaining*10));
        if(gate.Cooldown>0)return new(blue,ork,team,3,(int)Math.Ceiling(gate.Cooldown));
        return new(blue,ork,team,2,0);
    }

    internal string Holder=>Side==1?"GUARD":Side==-1?"ORKS":$"{Guard}   /   {Orks}";
    internal string State=>Step switch
    {
        1=>"HOLD 3 POSTS",
        2=>"READY",
        3=>$"RELOAD   {Time/60}:{Time%60:00}",
        4=>Time>0?$"CHARGE   {Time/10}.{Time%10}s":"CHARGED",
        5=>"FIRING",
        _=>null
    };
    internal string Map=>Step==0?null:
        Side==0?$"RAILGUN     GUARD  {Guard}     ORKS  {Orks}      /      HOLD 3 OF 4":
            $"RAILGUN     {Holder}      /      {State}";
}
