using System;
using UnityEngine;
using Princeps.Sunreach;

namespace Princeps.Ground;

internal static class Deployment
{
    // The first two stations are shared. Remainder are deck -1..3, ground 4..8.
    internal static int Row(int id)=>id>=4?id-2:id+3;
    internal static int Choice(int row,bool ground)=>ground&&row>=2?row+2:row-3;
}

// The order contains a local station id. We resolve it again at the exact handoff,
// never using the position or occupancy last displayed by the map.
internal sealed partial class Session
{
    bool ordersOpen,overview,landSheet;
    int selection=-2,order=-1,atPost=-1;
    int denied;
    readonly EntryState[] choices=new EntryState[4];
    readonly EntryState[] groundAccess=new EntryState[Stations.Count];
    float refreshOrders;
    const int MotorPool=-3,WestApron=-2,Walkway=-1;

    void CloseOrders()
    {
        ordersOpen=overview=false;
        display?.CloseTable();
    }

    void OrdersInput(Pad pad,bool focused)
    {
        if(!focused||pad.Tap(Button.Escape)||!titan.Present)
        {
            CloseOrders();return;
        }
        if(Playing&&pad.IsDown(Button.Roster)&&!overview)landSheet=trip!=null&&!trip.Rider.OnDeck;
        overview=Playing&&pad.IsDown(Button.Roster);
        if(wing?.CanRecall==true&&pad.Tap(Button.Support)&&(Playing||pad.IsDown(Button.Sprint)))
        {
            wing.Recall();
            refreshOrders=0;
            return;
        }
        if(!Playing&&pad.Tap(Button.Support))
        {
            ordersOpen=!ordersOpen;
            queueUntil=0;
            refreshOrders=0;
            if(ordersOpen)
            {
                selection=WestApron;
                landSheet=trip!=null&&!trip.Rider.OnDeck;
                Record.Event("orders","opened");
            }
        }
        if(!ordersOpen&&!overview)return;
        if(pad.Tap(Button.LeftPage)||pad.Tap(Button.RightPage))
        {
            landSheet=!landSheet;
            if(selection>WestApron)selection=landSheet?4:Walkway;
            refreshOrders=0;
            Record.Event("map",landSheet?"Sunreach":"Castigator");
        }
        if(!ordersOpen||trip!=null||summary!=null)return;
        int move=pad.Tap(Button.Previous)?-1:pad.Tap(Button.Next)?1:-Math.Sign(pad.Wheel);
        if(move!=0)
        {
            int row=Deployment.Row(selection);
            selection=Deployment.Choice((row+move+7)%7,landSheet);
        }
        if(Time.unscaledTime<refreshOrders)return;
        // The same update must publish the lane used to accept or refuse V.
        display?.AccessUpdated();
        refreshOrders=Time.unscaledTime+.18f;
        if(landSheet)
        {
            for(int j=0;j<groundAccess.Length;j++)
                groundAccess[j]=groundEntry.Pick(j,out _,out _);
            return;
        }
        for(int j=0;j<choices.Length;j++)
            choices[j]=Campaign.Infantry.Reinforcement(1,j,titan.Priest,out _);
    }

    bool PrepareOrder()
    {
        atPost=-1;
        // Returning from command resumes the existing body, pack, rounds and injuries.
        if(rider!=null)return true;
        if(order==MotorPool)
        {
            if(DepotOrder())return true;
            denied++;
            Record.Event("orders","Armour depot blocked");
            return false;
        }
        if(order<0)return true;
        if(order>=4)
        {
            int sector=order-4;
            if((uint)sector>=Stations.Count)return false;
            pollAt=0;
            FieldRoster();
            var clearance=rail!=null&&!rail.Public.CheckStreet(true)?EntryState.Occupied:
                groundEntry.Pick(sector,out entryFeet,out entryYaw);
            groundAccess[sector]=clearance;
            display?.AccessUpdated();
            boardRequested=clearance==EntryState.Free;
            if(boardRequested)atPost=order;
            else denied++;
            Record.Event("orders",$"ground={Stations.Id[sector]} state={clearance} yaw={entryYaw:f2} feet={entryFeet}");
            return boardRequested;
        }
        var status=Campaign.Infantry.Reinforcement(1,order,titan.Priest,out var site);
        if(status!=EntryState.Free)
        {
            choices[order]=status;
            display?.AccessUpdated();
            denied++;
            Record.Event("orders",$"rejected={order} state={status} stays=RTS");
            return false;
        }
        rider=new Motor(titan.City.Map,titan.City.Hull,titan.Priest,site.Foot/Footways.Scale,site.Yaw);
        atPost=order;
        Record.Event("orders",$"confirmed={order} cell={site.Cell} heading={site.Yaw:f2} local={site.Foot}");
        return true;
    }

    void MapView()
    {
        if(display==null)return;
        if(paused||!ordersOpen&&!overview&&
            (Playing||Campaign.Match.Clock>=respawnAt+5||respawnAt<=0))
        {
            display.CloseTable();
            return;
        }
        display.Castigator=rail?.Guns?.Gun;
        display.ReportSight=rail?.Public;
        display.Escorting=wing?.Step??EscortStep.Idle;
        display.RecallReady=wing?.CanRecall==true;
        display.DetailSize=wing?.Present??0;
        display.Deaths=casualties;
        display.Orders(Campaign,column.West,trip,landSheet?groundAccess:choices,selection,landSheet,ordersOpen,overview,
            Math.Max(0,respawnAt-Campaign.Match.Clock));
    }
}
