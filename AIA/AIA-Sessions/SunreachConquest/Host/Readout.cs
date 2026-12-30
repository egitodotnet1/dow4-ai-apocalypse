using System;
using UnityEngine;
using UnityEngine.UI;
using Princeps.Field;

namespace Princeps.Ground;

internal sealed partial class Display
{
    RawImage healthFrame,healthFill,impact,arc,frameLeft,frameRight;
    Texture2D FieldImage(string tag,int w,int h,Func<int,int,Color32> shade)
    {
        var map=store.Keep(new Texture2D(w,h,TextureFormat.RGBA32,false,false));
        map.name="Princeps "+tag;
        var pixels=new Color32[w*h];
        for(int j=0;j<h;j++)
        for(int i=0;i<w;i++) pixels[j*w+i]=shade(i,j);
        map.SetPixels32(pixels);map.Apply(false,true);
        map.wrapMode=TextureWrapMode.Clamp;
        return map;
    }

    // Keep the brass edge on the outside of each plate and a cut corner toward the centre.
    void Brass(RawImage target,int w,int h,bool right,bool both=false)
    {
        target.texture=FieldImage("plate",w,h,(i,j)=>
        {
            int x=right?w-1-i:i;
            int side=Math.Min(x,w-1-x),top=Math.Min(j,h-1-j);
            int bevel=(both?side:w-1-x)+top-11;
            if(bevel<0) return default;
            bool bar=!both && x>=3 && x<=5 && top>2;
            if(bar) return new Color32(203,156,81,237);
            if(side==0 || top==0 || bevel==0) return new Color32(9,12,12,215);
            if(side==1 || top==1 || bevel==1) return new Color32(166,136,87,165);
            if(top==2 && j>3) return new Color32(96,89,66,200);
            int d=(7*i+19*j+i*j*3)%6+(j>h/2?5:0);
            return new Color32((byte)(13+d),(byte)(18+d),(byte)(20+d),(byte)(206-Math.Max(0,9-top)));
        });
        target.color=Color.white;
    }

    void Signals()
    {
        impact=Block("injury",Color.white);
        impact.texture=FieldImage("edge",320,180,(i,j)=>
        {
            float x=MathF.Abs((i+.5f)/160-1), y=MathF.Abs((j+.5f)/90-1);
            float xx=x*x,yy=y*y;
            float edge=1-(1-xx*xx*xx*xx)*(1-yy*yy*yy*yy);
            return new Color32(212,51,31,(byte)(edge*196));
        });
        impact.enabled=false;
        arc=Block("bearing",Color.white);
        arc.texture=FieldImage("bearing",144,40,(i,j)=>
        {
            float x=Math.Abs(i-71.5f)/71.5f;
            float edge=35-x*x*28;
            float distance=edge-j;
            if(distance<0 || distance>11*(1-x*x)) return default;
            return distance<2?new Color32(255,203,151,245):new Color32(221,59,24,(byte)(252-112*x));
        });
        arc.enabled=false;
        healthFrame=Block("squad health frame",dark);
        healthFill=Block("squad health",ivory);
        frameLeft=Block("stamina notch",amber);
        frameRight=Block("magazine index",amber);
    }

    void Incoming(Runner player,Control pilot,bool native,float u)
    {
        float now=Time.unscaledTime;
        var h=Ride!=null?VitalsAt(now):native?pilot.Vitals:default;
        float flash=h.Flash(now);
        impact.enabled=(Ride!=null||native)&&flash>.008f;
        if(impact.enabled) impact.color=new Color(1,1,1,flash);
        float direction=Ride!=null?IncomingDirection(now,player):native && flash>.008f?pilot.Direction(player):float.NaN;
        arc.enabled=float.IsFinite(direction);
        if(arc.enabled)
        {
            float t=direction*Runner.Rad;
            Place(arc.rectTransform,MathF.Sin(t)*162*u,MathF.Cos(t)*162*u,106*u,30*u,-direction);
            arc.color=new Color(1,1,1,Math.Min(1,flash*7));
        }
    }
    void PlainBars(Runner player,Control pilot,bool native,bool vehicle,float u,float bar,float origin,float row)
    {
        var h=native?pilot.Vitals:default;
        bool shown=native && h.Valid && !optics;
        healthFrame.enabled=shown;healthFill.enabled=shown;
        if(shown)
        {
            float size=Math.Min(372*u,width*.383f);
            float life=h.Fraction;
            float y=row+(vehicle?0:10*u);
            Place(healthFrame.rectTransform,origin+size*.5f,y,size+4*u,8*u);
            Place(healthFill.rectTransform,origin+size*life*.5f,y,size*life,4.5f*u);
            healthFill.color=life<.23f?orange:life<.45f?amber:new Color(.85f,.86f,.77f,1);
        }
        bool stamina=!vehicle && !optics;
        frameLeft.enabled=stamina;
        if(stamina)
        {
            Place(frameLeft.rectTransform,origin+bar+3*u,row,2*u,7*u);
            frameLeft.color=player.Spent?orange:rested;
        }
        frameRight.enabled=rounds[0].enabled;
        if(frameRight.enabled)
        {
            Place(frameRight.rectTransform,width*.5f-146*u,row,2*u,8*u);
            frameRight.color=player.Rounds>0?amber:orange;
        }
    }
}
