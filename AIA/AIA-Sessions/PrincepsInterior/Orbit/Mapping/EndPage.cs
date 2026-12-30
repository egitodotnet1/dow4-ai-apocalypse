using System;
using UnityEngine;
using TMPro;
using Princeps.Sunreach;

namespace Princeps.Ground;

internal sealed partial class Session
{
    AfterAction summary;

    void FinishBattle()
    {
        if(Campaign.Match.Result==Outcome.Open||summary!=null)return;
        if(Playing)Dock("end of Sunreach");
        summary=new AfterAction(Campaign,column,casualties);
        queueUntil=respawnAt=0;
        selection=WestApron;
        landSheet=true;
        ordersOpen=true;
        display.Final=summary;
        display.AccessUpdated();
        Record.Event("score",$"winner={summary.Winner} time={summary.Seconds} limit={summary.OutOfTime} kills={summary.Kills} deaths={summary.Deaths} energy={summary.Power} guard={summary.Guard} ork={summary.Orks}");
    }
}

internal sealed partial class Display
{
    internal AfterAction Final;
    readonly TextMeshProUGUI[] finalGuard=new TextMeshProUGUI[7];
    static readonly string[] reportRows={"Tickets left","Combat cost","Area control cost",
        "Ground posts","Deck posts","Troops landed","Tanks lost"};

    void EndPage()
    {
        var after=Final;
        selected.enabled=marker.enabled=false;
        Write(gunLine,null);
        Write(ordersTime,$"{after.Seconds/60:00}:{after.Seconds%60:00}    /    "+(after.OutOfTime?"TIME LIMIT":"TICKETS DEPLETED"));
        Write(ordersTitle,after.Title);
        ordersTitle.color=after.Winner==Outcome.Guard?azure:after.Winner==Outcome.Orks?ember:paper;
        Write(timer,after.Power==0?"POWER RELAY    OFFLINE":after.Power==1?"POWER RELAY    GUARD":"POWER RELAY    ORKS");
        timer.color=after.Power==0?muted:Status(after.Power);
        for(int i=0;i<reportRows.Length;i++)
        {
            if(!finalGuard[i])
            {
                finalGuard[i]=Type(table,"Guard tally",null,azure,515,246-i*45,86,41,24,TextAlignmentOptions.MidlineRight);
                available[i].fontSizeMin=19;
                available[i].fontSizeMax=24;
            }
            Write(placeName[i],reportRows[i]);
            placeName[i].color=i==0?paper:muted;
            Write(finalGuard[i],after.Guard.Value(i).ToString());
            Write(available[i],after.Orks.Value(i).ToString());
            available[i].color=ember;
        }
        Write(personal,$"Deck kills    {after.Kills}\nDeaths        {after.Deaths}");
        Write(passengers,"A lost tank costs\nthree tickets.");
        Write(actionLine,"Left / Right    Change map                 F8    Return to RTS");
    }
}
