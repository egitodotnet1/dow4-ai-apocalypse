using System;
using Princeps.Transit;
using UnityEngine;

namespace Princeps.Ground;

// Only the reticle moves. No target selection, correction, new scene objects
// or extra world visibility. Match the gun's own ray, including side pods.
internal sealed partial class Session
{
    int dischargedAt=-1;
    BoreRay lastBarrel;
    readonly global::Sunreach.Sight.AirMark airMark=new();
    bool pods;

    void BarrelFired(in Discharge shot)
    {
        dischargedAt=Time.frameCount;
        lastBarrel=Boresight.Fired(shot);
    }

    void SightLine()
    {
        display.Barrel=default;
        display.KnownStrike=false;
        if(!trip.Driving||overview)airMark.Clear();
        else display.KnownStrike=airMark.Sample(sight.Position,sight.Rotation,sight.Fov,
            Screen.width,Screen.height,out display.AtStrike);
        if(!trip.Controls||overview||armour==null||Screen.height<=0)return;
        bool aircraft=trip.Driving;
        var lens=new VehicleLens(sight.Position,sight.Rotation,sight.Fov,sight.Shoulder,default);
        var gun=dischargedAt==Time.frameCount&&aircraft==(lastBarrel.Weapon<2)
            ?lastBarrel:aircraft?Boresight.Gun(AirSight.Read(Lift.Ship),pods):Boresight.Gun(column.West.Tank);
        if(!gun.Valid)return;
        float? range=armour.RangeMark(gun,eastTracks.Visible,hangar&&hangar.gameObject.activeSelf);
        float aspect=(float)Screen.width/Screen.height;
        display.Barrel=Boresight.Project(in lens,aspect,in gun,range);
    }
}

internal sealed partial class Display
{
    internal BoreDot Barrel;
    internal bool KnownStrike;
    internal global::Sunreach.Sight.Ink AtStrike;

    void PilotMark(int i,float angle)
    {
        var line=confirm[i];
        line.enabled=KnownStrike;
        if(!KnownStrike)return;
        var ink=AtStrike;
        float a=angle+MathF.PI*.25f;
        float x=ink.X-width*.5f,y=height*.5f-ink.Y;
        line.color=new Color(1,.98f,.933f,ink.Alpha);
        Place(line.rectTransform,x+MathF.Cos(a)*ink.Reach,y+MathF.Sin(a)*ink.Reach,ink.Length,ink.Stroke,90*i+45);
    }
    bool CentreOnBarrel(ref float x,ref float y)
    {
        if(Ride?.Controls!=true)return true;
        if(!Barrel.Visible)return false;
        x=(Barrel.Viewport.X-.5f)*width;
        y=(Barrel.Viewport.Y-.5f)*height;
        return true;
    }
}
