using System;
using System.IO;
using Princeps.Transit;
using UnityEngine;
// Staged materials use the same rendering mask as the transport.

namespace Princeps.Sunreach;

internal sealed partial class LandingCraft
{
    // All reads and decompression belong to the carrier worker. Stage advances
    // uploads on the main thread, before any structural sections are attached.
    internal sealed record Extra(MetalBook Metal,DeckBook Book)
    {
        internal static Extra Read(Airfield field,Func<string,Stream> open)
        {
            var metal=MetalBook.Optional(open);
            var deck=DeckBook.Optional(open,field.Art,field.Panels,metal);
            return new(metal,deck);
        }
    }

    Extra stock;
    readonly int shifts;
    Material plate;
    int machined;
    AirMetal alloy;
    DeckDisplay bridge;
    bool Installed=>bridge?.Built==true;
    internal HelmSeat Operator=>Installed?bridge.Seat:null;
    internal string Readout=>$"deck={Installed} walk={ferry.Hold.OpenDeck} crew={Operator?.UniformReady==true} coat={alloy?.ReadyMask??0} uv={(alloy?.Fitted??0)+machined}";
    void StageCabin(int stage)
    {
        if(stage==0)
        {
            alloy=new AirMetal(stock.Metal);
            surface[0]=alloy.Apply(0,plate);
        }
        if(stage==1)surface[1]=alloy.Apply(1,surface[1]);
        if(stage==2)surface[5]=alloy.Apply(5,surface[5]);
        if(stage<3)return;
        try
        {
            if(stage==3)
            {
                if(stock.Book==null||stock.Book.Coated&&(alloy.ReadyMask&1)==0||
                   !SystemInfo.SupportsTextureFormat(TextureFormat.BC7)||
                   QualitySettings.activeColorSpace!=ColorSpace.Linear)return;
                bridge=new DeckDisplay(stock.Book,detailed,surface[0],surface[6],
                    PuppetMask);
            }
            bridge?.Stage(stage-3);
        }
        catch(Exception e)when(e is not OutOfMemoryException)
        {
            // A partial fit must never open the collision corridor.
            bridge?.Dispose();bridge=null;
            Princeps.Ground.Record.Event("deckFallback",e.GetType().Name);
        }
    }
    const uint PuppetMask=1u;
    void FitUv(TransportData.SpanGroup original,TransportData.SpanGroup part,Vector2[] uv)
    {
        if(original.Finish!=0||original.Group>=7||alloy==null||(alloy.ReadyMask&1)==0)return;
        if(ReferenceEquals(original,part))alloy.Fit(original.Group,original.Vertices,uv);
        else if(Installed&&original.Group==0&&stock.Book.Coated)
        {
            // The worker already fitted these UVs before it split the hardware.
            machined=stock.Metal.Match(0,original.Vertices).Count;
        }
    }
    void FinishCabin()
    {
        if(Installed)bridge.Seal();
        else {bridge?.Dispose();bridge=null;}
        stock=null;
        alloy?.Seal();
        ferry.Hold.AdmitDeck(Installed);
    }
    void ShowCabin(bool visible)
    {
        if(!Installed)return;
        var ship=ferry.Ship;
        var state=ship.State;
        var gauges=ship.Feedback;
        var flow=ship.Flow;
        var reading=new DeckSignal(state.Rotation,gauges.Power,gauges.Lift,
            flow.Active?flow.Speed:ship.Speed,ship.Altitude,state.Landed,state.Velocity.Y);
        bridge.Draw(visible,reading);
    }
    void RestoreCabin()
    {
        bridge?.Dispose();bridge=null;
        stock=null;
        alloy?.Dispose();alloy=null;
        ferry.Hold.AdmitDeck(false);
    }
}
