using System;
using Princeps.Sunreach;
using Princeps.Transit;
using static Princeps.Sunreach.Metric;
using V=System.Numerics.Vector3;
using Q=System.Numerics.Quaternion;

namespace Princeps.Ground;

internal sealed partial class Ordnance
{
    readonly BlastWave wave=new();
    UnityEngine.Transform emitter;
    Penetration effects;
    internal bool HasPlume=>effects!=null;
    Sand surface;
    System.Threading.Tasks.Task<Convection> currents;
    FieldSound interval;
    internal void Introduce(System.Threading.Tasks.Task<GroundVoices> bank)
    {
        if(!emitter||bank==null)return;
        try{interval=new FieldSound(emitter,bank.GetAwaiter().GetResult());}
        catch(Exception e){Quiet(e);}
    }
    void Quiet(Exception reason)
    {
        Record.Event("valley","unavailable "+reason.GetType().Name+" "+reason.Message);
        var old=interval;interval=null;
        old?.Dispose();
    }
    RailSound audio;
    Q previous=Q.Identity;
    float sky=1;
    internal bool HasEmitter=>audio!=null;
    int peak,bright,arrivals,projections;
    float pressure;
    internal RailWitness Witness=>wave.Ear;

    void Lights(int layer)
    {
        emitter=Item(null,"Castigator rail pulse");
        emitter.gameObject.layer=layer;
    }

    void Storm(Sand map)
    {
        surface=map;
        if(!emitter||currents==null)return;
        try
        {
            var bank=currents.GetAwaiter().GetResult();
            effects=new Penetration(emitter,emitter.gameObject.layer,1,bank,map.Terrain,map.Before,map.Resting);
            Record.Event("arclight",$"ground ready distortion={effects.HasDistortion} light={effects.HasBedLight}");
        }
        catch(Exception e){Dim(e);}
        finally{currents=null;}
    }

    void Speaker(System.Threading.Tasks.Task<RailRooms> rooms)
    {
        if(!emitter)return;
        try
        {
            audio=new RailSound(emitter,rooms.GetAwaiter().GetResult());
            Record.Event("arclight","pressure sound ready");
        }
        catch(Exception e){Mute(e);}
    }

    void Mute(Exception reason)
    {
        var old=audio;
        audio=null;
        Record.Event("arclight","using deck fallback "+reason.Message);
        old?.Dispose();
    }

    internal void PauseEmission()
    {
        try{interval?.Pause();}catch(Exception e){Quiet(e);}
        try{audio?.Mix(Witness,previous,sky,.84f,true);}
        catch(Exception e){Mute(e);}
    }

    void Dim(Exception reason)
    {
        var fx=effects;
        effects=null;
        Record.Event("arclight","lighting unavailable "+reason.GetType().Name+" "+reason.Message);
        fx?.Dispose();
    }

    // The muzzle is on the publicly tracked Titan. A path requires a shot
    // already checked end to end in BattleGuns, including the observer's
    // knowledge at release. The snapshot never follows the victim afterwards.
    void Discharge(RailShot shot)
    {
        bool known=Guns.Witnessed(shot);
        wave.Launch(shot,known);
        moment.Release(Witness,gun.Up);
        if(known&&Witness.Active)
        {
            flash.Launch(new Battery.Ray(Origin,Axis),gun.Up,Mark,shot.FlightTime);
            projections++;
        }
    }

    internal void Observe(V eye)
    {
        wave.Listen(city.Clock,Guns?.Gun,eye,titan.Front.Match.Result==Outcome.Open);
        if(Witness.Charge>0)bright++;
        pressure=Math.Max(pressure,Witness.Pulse.Total);
    }

    internal Concussion Impulse(V eye,float open,float shake,float focus)=>
        wave.Feel(eye,city.Frame.Up,open,shake,focus);

    internal void Render(UnityEngine.Camera camera,float exterior,bool deck)
    {
        var gaze=Number(camera.transform.rotation);
        DrawHousing(camera);
        previous=gaze;
        sky=exterior;
        try{interval?.Present(city,Witness,Number(camera.transform.position),gaze,exterior,deck);}
        catch(Exception e){Quiet(e);}
        try{audio?.Mix(Witness,gaze,exterior,.84f);}
        catch(Exception e){Mute(e);}
        if(effects==null)return;
        try
        {
            effects.Draw(Witness,gaze);
            peak=Math.Max(peak,effects.Faces);
            if(Witness.Hit)arrivals++;
        }
        catch(Exception e){Dim(e);}
    }

    internal void Handover()
    {
        ClearHousing();
        wave.Clear();
        try{interval?.Clear();}catch(Exception e){Quiet(e);}
        flash.Stop();
        try{audio?.Clear();}catch(Exception e){Mute(e);}
        try{effects?.Clear();}catch(Exception e){Dim(e);}
    }

    public void Dispose()
    {
        try{interval?.Dispose();}catch(Exception e){Record.Fault("clear field sounds",e);}
        interval=null;
        try{scars?.Dispose();}catch(Exception e){Record.Fault("undo local sand",e);}
        scars=null;
        StopHousing();
        Record.Event("arclight",$"chargeFrames={bright} observed={projections} impactFrames={arrivals} peak={peak} capped={effects?.Clipped} pressure={pressure:f4} voices={audio?.Starts} reports={audio?.Reports}");
        try{try{audio?.Dispose();}finally{audio=null;effects?.Dispose();}}
        finally
        {
            effects=null;
            try{if(emitter)UnityEngine.Object.Destroy(emitter.gameObject);}
            finally{emitter=null;flash.Dispose();}
        }
    }
}
