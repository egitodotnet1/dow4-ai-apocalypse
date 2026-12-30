using System;
using static System.Math;

namespace Princeps.Sunreach;

// Record once at the final scoring step. Native RTS may continue afterwards.
internal readonly record struct Ledger(int Tickets,int Losses,int Pressure,int Field,int Deck,int Delivered,int Hulls)
{
    internal int Total=>Tickets+Losses+Pressure;
    internal static Ledger Final(Contest fight,Airlift ship,Squadron column)
    {
        int side=column.Side;
        int left=fight.Score(side);
        int loss=Min(Contest.Start-left,fight.Losses(side));
        int pressure=Contest.Start-left-loss;
        return new Ledger(left,loss,pressure,side>0?fight.Land.West:fight.Land.East,
            side>0?fight.Blue:fight.Orange,ship.Delivered,column.Losses);
    }

    internal int Value(int row)=>row switch
    {
        0=>Tickets,1=>Losses,2=>Pressure,3=>Field,4=>Deck,5=>Delivered,6=>Hulls,
        _=>throw new ArgumentOutOfRangeException(nameof(row))
    };
}

internal sealed class AfterAction
{
    internal readonly Outcome Winner;
    internal readonly Ledger Guard,Orks;
    internal readonly int Seconds,Kills,Deaths,Power;
    internal readonly bool OutOfTime;
    internal AfterAction(Front front,Platoon road,int deaths)
    {
        var match=front.Match;
        if(match.Result==Outcome.Open||match.Land==null)throw new InvalidOperationException("Match still in progress");
        Winner=match.Result;
        Guard=Ledger.Final(match,front.West,road.West);
        Orks=Ledger.Final(match,front.East,road.East);
        OutOfTime=match.Remaining<=0;
        Seconds=(int)Round(match.FinalTime);
        Kills=front.Infantry.Owner.Frags;
        Deaths=deaths;
        Power=match.Powered(1)?1:match.Powered(-1)?-1:0;
    }

    internal string Title=>Winner switch
    {
        Outcome.Guard=>"GUARD VICTORY",Outcome.Orks=>"ORK VICTORY",_=>"STALEMATE"
    };
}
