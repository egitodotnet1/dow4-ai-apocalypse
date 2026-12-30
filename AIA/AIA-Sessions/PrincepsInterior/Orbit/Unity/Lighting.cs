using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using U=UnityEngine.Object;
using static Princeps.Sunreach.Metric;

namespace Princeps.Sunreach;

// Keep only the eight strongest local lights near a human camera. The lamp glass is always emissive.
internal sealed class Lighting : IDisposable
{
    const int Limit=8;
    readonly StreetFile.Torch[] table;
    readonly Transform node;
    readonly HDAdditionalLightData[] sources=new HDAdditionalLightData[Limit];
    readonly int[] current=new int[Limit],chosen=new int[Limit];
    readonly float[] ranks=new float[Limit];
    double next;
    internal int Visible {get;private set;}
    internal int Changes {get;private set;}

    internal Lighting(Transform parent,StreetFile.Torch[] lights)
    {
        node=Item(parent,"Local spill");
        table=lights;
        Array.Fill(current,-1);
        try
        {
            for(int i=0;i<Limit;i++)
            {
                var item=Item(node,"Pool "+i).gameObject;
                var light=item.AddComponent<Light>();
                light.type=LightType.Point;
                light.shadows=LightShadows.None;
                var extra=item.GetComponent<HDAdditionalLightData>();
                if(!extra)extra=item.AddComponent<HDAdditionalLightData>();
                extra.type=HDLightType.Point;
                extra.shadowDimmer=0;
                item.SetActive(false);
                sources[i]=extra;
            }
        }
        catch {Dispose();throw;}
    }

    void Rank(Vector3 eye)
    {
        Array.Fill(chosen,-1);
        Array.Clear(ranks,0,Limit);
        for(int j=0;j<table.Length;j++)
        {
            var s=table[j];
            float d=(Point(s.Place)-eye).sqrMagnitude;
            if(d>Math.Max(8,s.Range*s.Range*2.93f))continue;
            float weight=s.Energy/(d+.313f);
            if(Array.IndexOf(current,j)>=0)weight*=1.17f;
            for(int i=0;i<Limit;i++)
            {
                if(weight<=ranks[i])continue;
                for(int k=Limit-1;k>i;k--)
                {
                    ranks[k]=ranks[k-1];
                    chosen[k]=chosen[k-1];
                }
                ranks[i]=weight;
                chosen[i]=j;
                break;
            }
        }
    }

    internal void Tick(Vector3 eye,bool aboard,double clock)
    {
        if(aboard&&clock<next)return;
        next=clock+(aboard?.117:0);
        if(!aboard&&Visible==0)return;
        if(aboard)Rank(eye);else Array.Fill(chosen,-1);
        Visible=0;
        for(int k=0;k<Limit;k++)
        {
            int id=chosen[k];
            if(id>=0)Visible++;
            if(id==current[k])continue;
            current[k]=id;
            Changes++;
            var m=sources[k];
            var o=m.gameObject;
            if(id<0){o.SetActive(false);continue;}
            var t=table[id];
            m.transform.localPosition=Point(t.Place);
            o.SetActive(true);
            m.color=new Color(t.Color.X,t.Color.Y,t.Color.Z);
            m.SetRange(t.Range*Parade.Scale);
            m.SetIntensity(Mathf.Clamp(t.Energy*916,116,4880),LightUnit.Lumen);
        }
    }

    public void Dispose()
    {
        if(!node)return;
        node.gameObject.SetActive(false);
        U.Destroy(node.gameObject);
    }
}
