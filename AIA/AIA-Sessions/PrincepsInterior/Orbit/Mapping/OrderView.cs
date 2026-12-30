using System;
using Princeps.Sunreach;
using Princeps.Transit;
using UnityEngine;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Princeps.Ground;

internal sealed partial class Display
{
    internal EscortStep Escorting;
    internal bool RecallReady;
    internal int DetailSize,Deaths;

    string SquadStatus(Front battle)
    {
        var ferry=battle.West;
        return Escorting switch
        {
            EscortStep.Approach=>$"Squad inbound   {DetailSize}",
            EscortStep.Transfer=>$"Boarding   {ferry.Seated}/{DetailSize}",
            EscortStep.Aboard=>$"Valkyrie   {DetailSize} aboard",
            EscortStep.Deck=>$"Your squad   {DetailSize} active",
            EscortStep.Queued=>$"Pickup queued   {DetailSize}",
            EscortStep.Home=>ferry.Return switch
            {
                Backhaul.Rally=>"Valkyrie inbound",
                Backhaul.Boarding=>$"Boarding   {ferry.Seated}/{DetailSize}",
                Backhaul.Aboard=>$"Returning   {DetailSize} aboard",
                _=>"Reforming at HQ"
            },
            EscortStep.Release or EscortStep.Confirm=>"Reforming at HQ",
            EscortStep.Failed=>"Check squad status",
            _=>ferry.Seated>0?$"Aboard   {ferry.Seated}":ferry.WillBoard?"Valkyrie at base":
                ferry.Ship.High?"Valkyrie at Titan":"Valkyrie in flight"
        };
    }

    internal void CloseTable()
    {
        if(command&&command.activeSelf)command.SetActive(false);
    }

    void LayoutTable()
    {
        commandW=UnityEngine.Screen.width;commandH=UnityEngine.Screen.height;
        float unit=Min(commandW/1550f,commandH/995f);
        if(table)table.transform.localScale=new Vector3(unit,unit,1);
        reminder.transform.localScale=new Vector3(unit,unit,1);
        reminder.GetComponent<RectTransform>().anchoredPosition=new Vector2(0,commandH*.5f-54*unit);
    }

    internal void AccessUpdated()=>mapUpdate=0;
    internal bool ShowsSecure(int selectedSite)=>table&&table.activeSelf&&
        lastSelection==selectedSite&&available[Deployment.Row(selectedSite)].text=="SECURE";

    internal void Orders(Front battle,Squadron tank,Journey trip,EntryState[] access,int selection,bool ground,bool open,bool roster,float delay)
    {
        bool map=open||roster;
        if(!command)OpenCanvas();
        if(!command.activeSelf){command.SetActive(true);mapUpdate=0;}
        if(map&&!table){MakeTable();commandW=0;}
        if(commandW!=UnityEngine.Screen.width||commandH!=UnityEngine.Screen.height)LayoutTable();
        if(table&&table.activeSelf!=map){table.SetActive(map);mapUpdate=0;}
        if(reminder.activeSelf==map)reminder.SetActive(!map);
        if(!map)
        {
            Write(reserveLine,delay>0?$"Reinforcements in {(int)Ceiling(delay)}s     F8   Deployment":"F8   Deployment        V   Join the fight");
            return;
        }
        if(!charted||onGround!=ground)SwitchMap(ground);
        if(Time.unscaledTime<mapUpdate&&lastSelection==selection)return;
        mapUpdate=Time.unscaledTime+.08f;lastSelection=selection;
        var match=battle.Match;
        var team=battle.Infantry;
        bool resume=trip!=null;
        bool ready=match.Result==Outcome.Open&&delay<=0;
        int left=(int)Ceiling(match.Remaining);
        Write(ordersTime,$"{left/60:00}:{left%60:00}");
        var gun=GunSignal.Read(match,Castigator);
        Write(gunLine,gun.Map);
        gunLine.color=gun.Step>=4?lamp:Status(gun.Side);
        Write(scoreA,$"{match.West}   GUARD");
        Write(scoreB,$"ORKS   {match.East}");
        if(Final!=null)
        {
            EndPage();
            Locations(battle,tank,trip,-9);
            return;
        }
        Write(ordersTitle,roster?"FIELD REPORT":resume?"RETURN TO DUTY":"DEPLOYMENT");
        bool relay=match.Powered(1);
        var supply=match.Sites[4];
        Write(timer,supply.Contested?"POWER RELAY    CONTESTED":relay?"POWER RELAY    ONLINE     14s reserves":
              match.Powered(-1)?"POWER RELAY    ORKS     21s reserves":"POWER RELAY    OFFLINE     21s reserves");
        timer.color=supply.Contested?lamp:Status(supply.Flag);
        Write(personal,$"Kills    {team.Owner.Frags}      Deaths    {Deaths}\nGround  {match.Land.West}/5     Deck  {match.Blue}/4");
        int onDeck=team.Count(1);
        string strength=Escorting==EscortStep.Deck&&onDeck==DetailSize?
            "Castigator garrison":$"Guard on deck    {onDeck}";
        Write(passengers,$"{strength}\n{SquadStatus(battle)}");
        bool pick=open&&!resume;
        selected.enabled=marker.enabled=pick;
        float row=246-Deployment.Row(selection)*45;
        selected.rectTransform.anchoredPosition=new Vector2(438,row);
        marker.rectTransform.anchoredPosition=new Vector2(207,row);
        for(int i=0;i<placeName.Length;i++)
        {
            int destination=Deployment.Choice(i,ground);
            int post=ground?i-2:i-3;
            var line=available[i];
            placeName[i].color=pick&&destination==selection?lamp:paper;
            if(post<0)
            {
                line.color=muted;
                if(destination==-3)
                {
                    bool near=tank.Active&&V.DistanceSquared(tank.Tank.State.Feet,Baneblade.Home.Feet)<64;
                    Write(line,!tank.Active?"REFITTING":tank.Manual?"CREWED":near?"BANEBLADE":"AWAY");
                    if(near)line.color=azure;
                }
                else Write(line,destination==-2?"SUNREACH":"CASTIGATOR");
                continue;
            }
            var flag=ground?match.Land.Field[post]:match.Sites[post];
            var state=access[post];
            string status=flag.Contested?"CONTESTED":flag.Flag<0?"ORKS":flag.Flag==0?"NEUTRAL":
                !pick?"GUARD":state switch
                {
                    EntryState.Free=>"SECURE",
                    EntryState.Disputed=>"DISPUTED",
                    EntryState.Occupied=>"OCCUPIED",
                    EntryState.Unsafe=>"UNDER FIRE",
                    _=>"UNAVAILABLE"
                };
            Write(line,status);
            line.color=flag.Contested||flag.Flag==1&&pick&&state!=EntryState.Free?lamp:Status(flag.Flag);
        }
        string message;
        if(match.Result!=Outcome.Open)
            message=match.Result switch {Outcome.Orks=>"ORK VICTORY",Outcome.Guard=>"GUARD VICTORY",_=>"STALEMATE"};
        else if(RecallReady)message=roster?"F8   Recall Cadians to base       Release TAB to return":"Shift + F8   Recall Cadians to base        V   Return to duty";
        else if(roster)message="Left / Right   Change map          Release TAB to return to your sights";
        else if(!ready)message=$"Reinforcements in {(int)Ceiling(delay)}s       Left / Right   Map        Up / Down   Select        F8   Close";
        else if(resume)message="Left / Right   Map        V   Resume at your position       F8   Close";
        else if(selection>=0&&access[ground?selection-4:selection]!=EntryState.Free)
            message="Choose a secure post       Left / Right   Map        Up / Down   Select        F8   Close";
        else message="Left / Right   Map        Up / Down   Select        V   Deploy        F8   Close";
        Write(actionLine,message);
        Locations(battle,tank,trip,pick?selection:-9);
    }
    int lastSelection;

    bool charted,onGround;
    const float FieldW=834,FieldH=646,FieldShift=.025f;
    void SwitchMap(bool ground)
    {
        charted=true;
        onGround=ground;
        mapUpdate=0;
        LegendFor(ground);
        Write(insetTag,ground?"CASTIGATOR":"SUNREACH");
        Write(mapTag,ground?"SUNREACH    /    GROUND":"SUNREACH    /    CASTIGATOR");
        float size=ground?DesertW:PlanW;
        Place(cityMap.rectTransform,ground?DesertX:PlanX,ground?DesertY:PlanY,size,size*.8f);
        if(ground)
        {
            Place(groundMap.rectTransform,PlanX,PlanY,FieldW,FieldH);
            groundMap.uvRect=new Rect(0,.5f-FieldShift-.5f*FieldH/FieldW,1,FieldH/FieldW);
        }
        else
        {
            Place(groundMap.rectTransform,DesertX,DesertY,DesertW,DesertW);
            groundMap.uvRect=new Rect(0,0,1,1);
        }
        for(int i=0;i<placeName.Length;i++)
        {
            string name=i switch
            {
                0=>"Armour depot",1=>"Guard airfield",
                _ when ground=>Stations.Code[i-2]+"   "+Stations.Name[i-2],
                2=>"Cathedral aisle",_=>((char)('A'+i-3))+"   "+Atlas.Names[i-3]
            };
            Write(placeName[i],name);
        }
        tether.enabled=relayDot.enabled=!ground;
        for(int k=0;k<5;k++)
        {
            fieldLeads[k].enabled=fieldCentres[k].enabled=ground;
            Write(letter[k],ground?Stations.Code[k]:k==4?"P":((char)('A'+k)).ToString());
        }
    }

    Vector2 CityCoord(V p)
    {
        float scale=(onGround?DesertW:PlanW)/121.5f;
        return new((onGround?DesertX:PlanX)-p.X*scale,(onGround?DesertY:PlanY)-(p.Z+5.4f)*scale);
    }

    Vector2 WorldCoord(V p)
    {
        float size=onGround?FieldW:DesertW;
        return new((onGround?PlanX:DesertX)+p.X*(size/2518.224f),
                   (onGround?PlanY+FieldShift*size:DesertY)+p.Z*(size/2518.224f));
    }

    void Locations(Front front,Squadron tank,Journey trip,int choice)
    {
        int used=0;
        foreach(var m in front.Infantry.Roster)
        {
            if(onGround||m.Side<0||m.Player||!m.OnBoard)continue;
            var arrow=friends[used++];
            arrow.enabled=true;
            arrow.rectTransform.anchoredPosition=CityCoord(m.Feet);
        }
        for(int j=used;j<friends.Length;j++)friends[j].enabled=false;
        for(int i=0;i<5;i++)
        {
            var post=onGround?front.Match.Land.Field[i]:front.Match.Sites[i];
            var point=onGround?WorldCoord(front.Match.Land.Centre[i]):CityCoord(front.Paths.Center[i]);
            var shade=post.Contested?lamp:Status(post.Flag);
            if(onGround)
            {
                fieldCentres[i].rectTransform.anchoredPosition=point;
                fieldLeads[i].rectTransform.anchoredPosition=point+new Vector2(0,14);
                fieldCentres[i].color=fieldLeads[i].color=shade;
                point+=new Vector2(0,50);
            }
            else if(i==4)
            {
                relayDot.rectTransform.anchoredPosition=point;
                Place(tether.rectTransform,point.x-40,point.y+18,88,2,-24.2277f);
                point+=new Vector2(-80,36);
            }
            postField[i].rectTransform.anchoredPosition=letter[i].rectTransform.anchoredPosition=point;
            letter[i].color=shade;
            track[i].color=post.Contested?lamp:Status(Math.Sign(post.Bar));
            float reach=34*Abs(post.Bar);
            Place(track[i].rectTransform,point.x,point.y-16,Max(.1f,reach),3);
        }
        selectedPost.enabled=choice>=-3;
        tankDot.enabled=tank.Active;
        if(tank.Active)tankDot.rectTransform.anchoredPosition=WorldCoord(tank.Tank.State.Feet);
        if(choice==-3)selectedPost.rectTransform.anchoredPosition=WorldCoord(Baneblade.Home.Feet);
        if(choice>=0)selectedPost.rectTransform.anchoredPosition=postField[onGround?choice-4:choice].rectTransform.anchoredPosition;
        if(choice==-1)selectedPost.rectTransform.anchoredPosition=CityCoord(District.Home*Footways.Scale);
        if(choice==-2)selectedPost.rectTransform.anchoredPosition=WorldCoord(Princeps.Transit.Valkyrie.Home.Feet);
        float size=choice switch {-3 or -2=>onGround?24:15,-1=>13,_=>47};
        selectedPost.rectTransform.sizeDelta=new Vector2(size,size);
        ownDot.enabled=trip!=null&&trip.Rider.OnDeck;
        worldDot.enabled=trip!=null&&!trip.Rider.OnDeck;
        if(ownDot.enabled)ownDot.rectTransform.anchoredPosition=CityCoord(trip.Man.Foot);
        if(worldDot.enabled)worldDot.rectTransform.anchoredPosition=WorldCoord(trip.Feet);
        movingCity.rectTransform.anchoredPosition=WorldCoord(front.City.Frame.Center);
        aircraft.rectTransform.anchoredPosition=WorldCoord(front.West.Ship.Air.Feet);
        RouteAndPosition(front,trip);
    }
}
