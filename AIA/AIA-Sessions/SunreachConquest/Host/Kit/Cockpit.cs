using System;
using UnityEngine;
using static Princeps.Sunreach.Metric;
using N=System.Numerics;

namespace Princeps.Sunreach;

internal sealed partial class LandingCraft
{
    Transit.StationArt panelArt;
    Transform stations,airspeed,altimeter,park;
    bool panelShown;

    // The instrument shell, indices, and parking lamp have one local texture.
    // Keep the world depth buffer and remove this detail at a distance.
    static void PaintInstruments(Material m)
    {
        m.SetVector("_BaseColor",new Vector4(1.18f,1.17f,1.14f,1));
        if(!m.HasProperty("_EmissiveColorMap")||!m.HasProperty("_EmissiveExposureWeight"))return;
        m.SetFloat("_EmissiveExposureWeight",0);
        if(m.HasProperty("_AlbedoAffectEmissive"))m.SetFloat("_AlbedoAffectEmissive",1);
        // In Sunreach this preserves the dial faces and brushed metal in the
        // shadow of the roof. Keep the dark texels dark, including in HDR.
        m.SetVector("_EmissiveColor",new Vector4(.46f,.45632f,.42688f,1));
    }

    void StageStation(int index)
    {
        if(index==0)
        {
            stations=Item(detailed,"Avionics");
            stations.gameObject.SetActive(false);
            Paint(9);
            return;
        }
        var node=Attach(panelArt.Stations[index-1],stations);
        switch(index)
        {
            case 3:
                airspeed=node;
                node.localPosition=new Vector3(-.646f,5.133f,9.797f);
                break;
            case 4:
                altimeter=node;
                node.localPosition=new Vector3(.646f,5.133f,9.797f);
                break;
            case 5:
                park=node;
                node.localPosition=Installed?new Vector3(-.141f,5.297f,9.765f):new Vector3(0,5.054f,9.909f);
                break;
        }
    }

    static N.Quaternion Dial(float scale)=>N.Quaternion.CreateFromAxisAngle(N.Vector3.UnitZ,
        (135-270*Math.Clamp(scale,0,1))*MathF.PI/180);

    void ReadDials(N.Vector3 eye,bool seat)
    {
        bool visible=seat||N.Vector3.DistanceSquared(eye,ferry.Air.Feet)<(panelShown?36*36:29*29);
        if(visible!=panelShown)
        {
            stations.gameObject.SetActive(visible);
            panelShown=visible;
        }
        if(!visible)return;
        airspeed.localRotation=Spin(Dial((ferry.Ship.Expert.Active?ferry.Air.Velocity.Length():ferry.Ship.Speed)/80));
        altimeter.localRotation=Spin(Dial(ferry.Ship.Altitude/320));
        if(park.gameObject.activeSelf!=ferry.Air.Landed)park.gameObject.SetActive(ferry.Air.Landed);
    }
}
