using System;
using Princeps.Sunreach;

namespace Princeps.Transit;

// Loading reads verified ordinary data only. No Unity or IL2CPP on the worker.
internal sealed class Airfield
{
    internal readonly Sand Ground;
    internal readonly Traffic Traffic;
    internal readonly Ferry Transport;
    internal readonly TransportData Art;
    internal readonly StationArt Panels;

    internal Airfield(District city)
    {
        using var earth=District.Checked(Charter.Surface,Charter.SurfaceSha);
        Ground=new Sand(earth);
        using var plane=District.Checked(Charter.Shuttle,Charter.ShuttleSha);
        Art=new TransportData(plane);
        using var cockpit=District.Checked(Charter.Instruments,Charter.Hardware);
        Panels=new StationArt(cockpit);
        Transport=new Ferry(Art.Ramp);
        Traffic=new Traffic(city,Ground);
        Transport.Berth.Follow(city.Frame,0);
    }
}
