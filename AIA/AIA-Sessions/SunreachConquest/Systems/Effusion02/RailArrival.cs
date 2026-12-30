using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Transit;

internal readonly record struct RailCue(int Clip,int Instance,int Frame,float Volume,float Pan,float Hz)
{
    internal int Start
    {
        get
        {
            int marker=Clip==(int)ReportClip.Cannon?RailPCM.Marker:0;
            return Clip!=0&&Frame-marker<=RailPCM.Rate/12?marker:Frame;
        }
    }
}

// Seven bounded lanes. Dry motor, pressure front and authorized contact keep
// their proven sources. One report drives both environmental responses.
internal sealed class RailArrival
{
    internal const int Count=7;
    internal readonly RailCue[] Voices=new RailCue[Count];
    readonly RailMix nearby=new();
    float headroom;
    int silent;
    double lastClock;
    bool tracked;

    internal void Clear()
    {
        nearby.Clear();
        Array.Clear(Voices);
        tracked=false;
        silent=0;
    }

    void Put(int i,int clip,int number,int frame,float volume,float pan,float cutoff)
    {
        if(number==0||frame<0||frame>=RailRooms.Frames(clip)||!(volume>0))return;
        float ceiling=clip switch {0=>.724f,1=>.583f,2=>.808f,3 or 4=>.784f,5=>.47f,_=>.45f};
        headroom+=ceiling*volume;
        Voices[i]=new(clip,number,frame,volume,pan,cutoff);
    }

    void Air(RailWitness w,Quaternion gaze,float sky)
    {
        if(!w.Active||(w.Allowed&Signs.Muzzle)==0||!w.Report.Heard||silent==w.Shot.Number)return;
        var delta=w.Report.Source-w.Eye;
        float distance=delta.Length();
        float aperture=sky*sky;
        float low=Math.Clamp(distance/3050,0,1);
        float air=.158f+.842f/Sqrt(1+distance*distance/(421f*421f));
        float near=1-Math.Clamp((distance-420)/1840,0,1);
        var right=Transform(UnitX,Quaternion.Normalize(gaze));
        float pan=Dot(delta,right)/Max(1,distance)*(.389f+.516f*sky)*near;
        float cutoff=(1110+(750+15800*Exp(-distance/895))*aperture)*(1-.48f*low);
        int serial=w.Shot.Number;
        int t=(int)Round(w.Report.Age*RailPCM.Rate);
        Put(1,1,serial,t+RailPCM.Marker,air*(.66f+.34f*sky),pan,cutoff);
        float tail=(.278f+.182f*air)*(.59f+.41f*sky);
        Put(4,RailRooms.Valley,serial,t,tail,0,(883+5500*aperture)/(1+1.95f*low));
        // Keep an inaudible exterior lane in phase so that crossing the
        // ramp mid-report opens the cabin response without a second attack.
        float chamber=(.51f-.509f*sky)*(.42f+.58f*air);
        Put(5,RailRooms.Transport,serial,t,chamber,0,1240-425*low);
    }

    void Below(RailWitness w,Quaternion gaze,float sky)
    {
        if(!w.Through||!w.Breakout.Heard)return;
        var to=w.Breakout.Source-w.Eye;
        float d=to.Length(),low=Min(1,d/2100f);
        float pan=Dot(Transform(UnitX,Quaternion.Normalize(gaze)),to)/Max(1,d);
        float spread=pan*(.33f+.30f*sky)*(1-low*.62f);
        float level=(.327f+.673f/Sqrt(1+d*d/(476f*476f)))*(.66f+.34f*sky)*.872f;
        float tone=682f+(4720+7150*Exp(-d/460))*sky*sky;
        Put(6,(int)ReportClip.Earth,w.Shot.Number,(int)Round(w.Breakout.Age*RailPCM.Rate),level,spread,tone);
    }

    internal void Resolve(RailWitness w,Quaternion gaze,float sky,float volume)
    {
        if(w==null||!Steering.Unit(gaze)||!float.IsFinite(sky)||!float.IsFinite(volume))
        {
            Clear();return;
        }
        bool jump=tracked&&(w.Clock<lastClock||w.Clock-lastClock>.4);
        if(jump)
        {
            Clear();
            if(w.Active&&w.Age>.4f)silent=w.Shot.Number;
        }
        tracked=true;lastClock=w.Clock;
        Array.Clear(Voices);
        if(!w.Active&&w.Charge<=0){nearby.Clear();return;}
        if(w.Active&&w.Shot.Number==silent)return;
        sky=Math.Clamp(sky,0,1);
        headroom=0;
        nearby.Resolve(w,gaze,sky,1);
        for(int i=0;i<nearby.Voices.Length;i++)
        {
            if(i==1)continue;
            ref readonly var local=ref nearby.Voices[i];
            float weight=i==3&&w.Through ? .49f:1;
            Put(i,(int)local.Clip,local.Instance,local.Frame,local.Volume*weight,local.Pan,local.Hz);
        }
        Air(w,gaze,sky);
        Below(w,gaze,sky);
        float factor=Math.Clamp(volume,0,1)*Min(1,.855f/Max(.001f,headroom));
        for(int i=0;i<Count;i++)
        {
            var q=Voices[i];
            Voices[i]=q.Instance!=0&&factor>0?q with {Volume=q.Volume*factor}:default;
        }
    }
}
