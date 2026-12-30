using System;
using System.Collections.Generic;
using UnityEngine;
using Princeps.Field;

namespace Princeps.Ground;

internal sealed partial class Session
{
    readonly Dictionary<string,GameObject> railings=new();
    GameObject open,hood;
    Transform compass,speedTape;
    readonly Transform[] sliders=new Transform[2];
    float roseAt;
    readonly Transform[] arms=new Transform[2],pointers=new Transform[2];

    static void Illumination(GameObject station,bool leather)
    {
        var mesh=station.GetComponent<MeshRenderer>();
        mesh.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
        var finish=mesh.sharedMaterials;
        void Lamp(int index,Color value)
        {
            if(finish[index] && finish[index].HasProperty("_EmissiveColor")) finish[index].SetColor("_EmissiveColor",value);
        }
        Lamp(0,new Color(2.4f,3.1f,3.5f,1));
        Lamp(1,new Color(9,8.5f,7.4f,1));
        Lamp(2,new Color(.32f,.43f,.38f,1));
        Lamp(3,new Color(141,62,9,1));
        Lamp(4,leather?new Color(4.3f,3.2f,2.8f,1):new Color(13,100,87,1));
        Lamp(5,leather?new Color(8,6,4,1):new Color(38,4,1,1));
    }
    void FitControls()
    {
        int layer=owned.Foreground(actor.Layer);
        hood=Puppet.Sight(owned,layer,null,new Furniture(default(Hull),true),"armour sight");
        Illumination(hood,false);
        var bezel=Puppet.Sight(owned,layer,hood.transform,Furniture.Mantel(),"brow and shutters");
        var card=Puppet.Sight(owned,layer,hood.transform,Furniture.Compass(),"compass rose");
        compass=card.transform;compass.localPosition=Furniture.CompassSocket.U();
        var tape=Puppet.Sight(owned,layer,hood.transform,Furniture.Tape(),"ground speed");
        speedTape=tape.transform;speedTape.localPosition=Furniture.TapeSocket.U();
        Illumination(tape,false);
        Illumination(bezel,false);Illumination(card,false);
        for(int i=0;i<2;i++)
        {
            bool right=i!=0;
            var needle=Puppet.Sight(owned,layer,hood.transform,Furniture.Pointer(right),right?"course":"speed");
            pointers[i]=needle.transform;
            pointers[i].localPosition=Furniture.Dial(right).U();
            var hand=Puppet.Sight(owned,layer,hood.transform,Furniture.Tiller(right),right?"right tiller":"left tiller");
            var slider=Puppet.Sight(owned,layer,hood.transform,Furniture.Tab(),right?"starboard command":"port command");
            sliders[i]=slider.transform;
            Illumination(slider,false);
            arms[i]=hand.transform;
            Illumination(needle,false);Illumination(hand,true);
        }
    }
    void ShowInstruments()
    {
        if(!hood) FitControls();
        var eye=player.View;
        hood.transform.SetPositionAndRotation(eye.Position.U(),eye.Rotation.U());
        hood.transform.localScale=Instruments.Size(eye.Fov,Screen.width/(float)Math.Max(1,Screen.height)).U();
        var read=control.Gauges;
        speedTape.localScale=new Vector3(read.Bar,1,1);
        compass.localRotation=Quaternion.AngleAxis(player.Heading,Vector3.forward);
        if(Record.Inspect && Time.unscaledTime>roseAt)
        {
            roseAt=Time.unscaledTime+.27f;
            var north=compass.localRotation*Vector3.up;
            float heading=MathF.Atan2(-north.x,north.y)/Runner.Rad;
            Record.Event("helmGauge",FormattableString.Invariant(
                $"heading={player.Heading:0.00} card={heading:0.00} port={read.Port:0.000} starboard={read.Starboard:0.000} relative={read.Deflection:0.00} tape={speedTape.localScale.x:0.000} kph={read.MetresPerSecond*3.6f:0.0}"));
        }
        pointers[0].localRotation=Quaternion.AngleAxis(read.Needle,Vector3.forward);
        pointers[1].localRotation=Quaternion.AngleAxis(read.Deflection,Vector3.forward);
        for(int i=0;i<2;i++)
        {
            float force=i==0?read.Port:read.Starboard;
            sliders[i].localPosition=Furniture.TrackSlot(i==0?-1:1).U()+Vector3.right*Furniture.Sleeve(force);
            Quaternion tilt=Quaternion.AngleAxis(force*6.1f,Vector3.right);
            var joint=Vector3.up*.143f;
            arms[i].localPosition=Furniture.Stick(i!=0).U()+tilt*joint-joint;
            arms[i].localRotation=tilt;
        }
        if(!hood.activeSelf) hood.SetActive(true);
    }
    void StowStation()
    {
        waiting=false;
        HideHold();
        pair?.Reset();
        boltKit?.Hide();
        if(open) open.SetActive(false);
        open=null;
        if(hood) hood.SetActive(false);
    }
    void ShowStation()
    {
        bool mounted=control?.Mounted==true;
        bool rail=mounted && control.PassengerStep;
        bool periscope=mounted && control.ProtectedSight && !player.View.Shoulder;
        if(mounted && control.Passenger && !control.InBay && Bay.HasRoom(control.Fit.Unit))PrepareHold();
        if(!rail && open)
        {
            open.SetActive(false);
            open=null;
        }
        if(periscope) ShowInstruments();
        else if(hood && hood.activeSelf) hood.SetActive(false);
        if(mounted && control.HoldActive && walker!=null)
        {
            ShowHold();
            return;
        }
        HideHold();
        if(rail)
        {
            if(!railings.TryGetValue(control.Fit.Unit,out var bar))
            {
                bar=Puppet.Sight(owned,actor.Layer,null,new Furniture(control.Fit,false),"passenger rail");
                railings.Add(control.Fit.Unit,bar);
            }
            if(open && open!=bar) open.SetActive(false);
            open=bar;
            if(!bar.activeSelf) bar.SetActive(true);
            var turn=control.VehicleTurn;
            var at=control.SideOrigin;
            bar.transform.SetPositionAndRotation(at,turn);
            if(control.Passenger && control.Suited)
            {
                actor.Show(player,false,at,turn,.009f*MathF.Sin(player.Age*5.3f));
                return;
            }
        }
        if(mounted && actor.Root.activeSelf) actor.Root.SetActive(false);
    }
}
