using System;
using Princeps.Sunreach;
using Princeps.Transit;
using ContactKind=Princeps.Transit.ContactKind;
using static Princeps.Sunreach.Metric;
using static System.Numerics.Vector3;
using V=System.Numerics.Vector3;
using Q=System.Numerics.Quaternion;
using UnityEngine;

namespace Princeps.Ground;

internal sealed partial class Session
{
    Transform inkRoot;
    GroundInk contact;
    int peakContacts,inkFaces;
    Detachment rampOwner;

    float DrySand(float x,float z)
    {
        float y=Site.Ground.Terrain(x,z);
        return y<=-59||Site.Ground.Molten(new V(x,y,z))?float.NaN:y;
    }

    void SetFooting(int layer)
    {
        inkRoot=Item(null,"Ground support");
        inkRoot.gameObject.layer=layer;
        contact=new GroundInk(inkRoot,layer,1,DrySand);
        Record.Event("contact",$"available={contact.Available} issue={contact.Fault}");
    }

    void PersonContact(V feet,Q rotation)
    {
        if(Math.Abs(DrySand(feet.X,feet.Z)-feet.Y)<.09f)
            contact.Add(ContactKind.Infantry,feet,rotation,true,true);
    }

    void Landed(Airlift carrier,ContactKind kind)
    {
        var f=carrier.Ship;
        if(!f.Air.Landed||f.High)return;
        var p=f.Air.Feet;
        if(!(Math.Abs(DrySand(p.X,p.Z)-p.Y)<.22f))return;
        contact.Add(kind,p,f.Air.Rotation,true,true,f.Hold.Ramp);
        foreach(var q in carrier.Seats)
        {
            if(!q.Present||q.Feet.Z>Cabin.Toe-.02f)continue;
            var figure=titan.Formations.Men[q.Unit.Slot];
            if(figure.Shown)PersonContact(figure.Position,figure.Rotation);
        }
    }

    void Tracks(Squadron state,ContactKind kind)
    {
        var t=state.Tank.State;
        var p=t.Feet;
        if(Math.Abs(DrySand(p.X,p.Z)-p.Y)<.41f)
            contact.Add(kind,p,t.Rotation,true,true);
    }

    void ShowFooting(V eye)
    {
        if(contact?.Enabled!=true)return;
        contact.Begin(eye);
        // Use exactly the same visibility decisions as the current render.
        if(titan.Flight.Close)Landed(Campaign.West,ContactKind.Valkyrie);
        if(hangar&&hangar.gameObject.activeSelf)Landed(Campaign.East,ContactKind.Warkopta);
        if(westTracks.Visible)Tracks(column.West,ContactKind.Baneblade);
        if(eastTracks.Visible)Tracks(column.East,ContactKind.KillBursta);
        // Native positions are periodic. Avoid a trailing patch by requiring
        // a stationary local squad beside the ramp and a recent sample.
        var g=rampOwner;
        if(Playing&&g!=null&&g.Verified&&!g.Cargo&&Time.unscaledTime-g.Observed<.19f&&
           !KingArt.BattleLib.Battle.OrderSystem.HasActiveOrder(g.Entity)&&DistanceSquared(eye,g.Centre)<45*45)
            foreach(var p in g.Positions)PersonContact(p,Lift.Home.Rotation);
        contact.End();
        peakContacts=Math.Max(peakContacts,contact.Count);
        inkFaces=Math.Max(inkFaces,contact.Triangles);
    }

    void ClearFooting()
    {
        try
        {
            if(contact==null)return;
            Record.Event("contact",$"max={peakContacts} faces={inkFaces} uploads={contact.Uploads} fault={contact.Fault}");
            contact.Dispose();
        }
        finally
        {
            contact=null;
            rampOwner=null;
            if(inkRoot)UnityEngine.Object.Destroy(inkRoot.gameObject);
            inkRoot=null;
        }
    }
}
