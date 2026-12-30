using System;
using Demeisen.F30.Bore;
using UnityEngine;
using UnityEngine.Rendering;
using Princeps.Sunreach;
using UnityEngine.Rendering.HighDefinition;
using static Princeps.Sunreach.Metric;
using Supply=Demeisen.F30.Bore.Carrier;
using Ride=Princeps.Sunreach.Carrier;
using N=System.Numerics;
using U=UnityEngine.Object;
using Shots=Princeps.Sunreach.Battery;

namespace Princeps.Ground;

// Reuse the actual round and donor exhaust sheets. Freeze the shot frame on the
// trigger edge. Only the white ring remains tied to the retracting lip.
internal sealed class Deposition:IDisposable
{
    readonly Ride titan;
    readonly Release calibration;
    readonly Transform anchor;
    readonly Corona bank;
    readonly Haze clouds;
    readonly Supply dart;
    readonly HDAdditionalLightData gas,hit;
    readonly Quaternion alignment;
    N.Vector3 mark;
    float duration,contact;
    bool live,impact;
    int views;

    internal Deposition(int layer,Ride carrier)
    {
        titan=carrier;
        try
        {
            calibration=new Release(titan.City.Route.Rig);
            alignment=Quaternion.Inverse(Quaternion.LookRotation(Point(calibration.Direction),Point(calibration.Up)));
            anchor=Item(null,"Air around the railgun");
            anchor.gameObject.layer=layer;
            anchor.localScale=Vector3.one*Parade.Scale;
            bank=new Corona(PressureData.Sheets);
            clouds=new Haze(anchor,bank);
            dart=new Supply(anchor,calibration,carrier.Model);
            gas=Pulse("Arc light",new Color(.79f,.89f,1),36);
            hit=Pulse("Kinetic spark",new Color(1,.61f,.31f),10);
            Record.Event("blast",$"sheets={Donors.Source} direct={bank.Direct} speed={Shots.Speed}");
        }
        catch{Dispose();throw;}
    }

    HDAdditionalLightData Pulse(string name,Color color,float range)
    {
        var item=Item(anchor,name).gameObject;
        var light=item.AddComponent<Light>();
        light.type=LightType.Point;
        light.shadows=LightShadows.None;
        var extra=item.GetComponent<HDAdditionalLightData>();
        if(!extra)extra=item.AddComponent<HDAdditionalLightData>();
        extra.type=HDLightType.Point;
        extra.shadowDimmer=0;
        extra.color=color;
        extra.SetRange(range);
        item.SetActive(false);
        return extra;
    }

    internal void Launch(Shots.Ray origin,N.Vector3 top,N.Vector3 goal,float seconds)
    {
        if(live)Stop();
        var turn=Quaternion.LookRotation(Point(origin.Axis),Point(top))*alignment;
        var at=Point(origin.Origin)-turn*Point(calibration.Origin)*Parade.Scale;
        anchor.SetPositionAndRotation(at,turn);
        mark=goal;
        duration=seconds;
        impact=false;
        live=true;
        views=0;
    }

    internal void Strike(bool confirmed,float dt)
    {
        impact=confirmed;
        contact=dt;
    }

    static void LightAt(HDAdditionalLightData lamp,Vector3 at,float amount)
    {
        var obj=lamp.gameObject;
        bool needed=amount>340;
        if(obj.activeSelf!=needed)obj.SetActive(needed);
        if(!needed)return;
        lamp.transform.position=at;
        lamp.SetIntensity(amount,LightUnit.Lumen);
    }

    internal void Tick(float age,Shots.Ray barrel,bool measured)
    {
        if(!live||!Camera.main)return;
        float along=Math.Clamp(age,0,duration)*Shots.Speed/Parade.Scale;
        var lip=Number(anchor.InverseTransformPoint(Point(barrel.Origin)));
        var bore=Number(anchor.InverseTransformDirection(Point(barrel.Axis)));
        bool flying=age<duration;
        var bullet=calibration.Origin+along*calibration.Direction;
        var state=new Flight(age,flying,age<.047f,age<Release.Lit,age<Release.Cloud,age>0&&age<Release.Fade,
            1,along,bullet,lip,calibration.Direction,MathF.Exp(-27.6f*age));
        dart.Move(state,Math.Max(titan.Band,0));
        // The measured air volume and metal response replace the legacy
        // light and gas only. The physical round and hit lamp are independent.
        if(!measured)
        {
            clouds.Draw(calibration,state,bore,Camera.main.transform);
            LightAt(gas,Point(barrel.At(2.62f)),3664000*MathF.Exp(-age*33));
        }
        LightAt(hit,Point(mark),impact?540000*MathF.Exp(-(age-contact)*31):0);
        views++;
    }
    public void Stop()
    {
        if(!live)return;
        live=false;
        gas.gameObject.SetActive(false);
        hit.gameObject.SetActive(false);
        if(Camera.main)
        {
            dart.Move(default,0);
            clouds.Draw(calibration,default,calibration.Direction,Camera.main.transform);
        }
        Record.Event("pressure",$"tickViews={views} peak={clouds.Peak} seen={clouds.SeenPeak} scale={Parade.Scale} bolt={dart.Frames} peakError={clouds.Worst:f6}");
    }
    public void Dispose()
    {
        try{clouds?.Dispose();dart?.Dispose();}
        finally
        {
            if(anchor)U.Destroy(anchor.gameObject);
            bank?.Dispose();
        }
    }
}
