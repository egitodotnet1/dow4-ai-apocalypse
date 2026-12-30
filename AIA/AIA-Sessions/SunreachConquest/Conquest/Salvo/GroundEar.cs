using System;
using System.Numerics;
using Princeps.Transit;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Sunreach;

internal readonly record struct FieldCue(int Clip,double Time,float Gain,float Pan,float Metres);
internal sealed class GroundEar
{
    readonly record struct Send(int Clip,double At,Vector3 AtPoint);
    readonly Send[] waiting=new Send[16];
    readonly FieldCue[] voices=new FieldCue[8];
    int head,number;
    bool soil,dust,tracking;
    double previous;
    internal int Count {get;private set;}
    internal int Overruns {get;private set;}
    internal FieldCue Read(int index)=>index>=0&&index<Count?voices[index]:throw new ArgumentOutOfRangeException();
    internal bool Reset {get;private set;}

    internal void Clear()
    {
        Count=head=0;
        soil=dust=tracking=false;
        number=0;
        previous=0;
        Reset=true;
    }
    void Add(int clip,double t,float gain,float pan,float d)
    {
        if(Count>=voices.Length){Overruns++;return;}
        voices[Count++]=new(clip,t,gain,pan,d);
    }
    void Foot(Parade route,double now,int foot,bool planted)
    {
        double fraction=(planted?.467:.033)+.5*foot;
        long k=(long)Math.Floor(now/route.Period-fraction);
        double time=(k+fraction)*route.Period;
        if(!(time>previous&&time<=now)||k<0)return;
        int station=(int)((k+(planted?1:0))%route.Sequences);
        var p=route.Sites[station].Shoe(foot).Center;
        if(head>=waiting.Length){Overruns++;return;}
        waiting[head++]=new(planted?foot:2,time,p);
    }
    internal void Step(Parade route,double now,RailWitness w,Vector3 eye,Quaternion view,float sky,bool onDeck)
    {
        Count=0;
        Reset=false;
        if(!double.IsFinite(now)||!float.IsFinite(eye.LengthSquared()+view.LengthSquared()+sky)||
           Abs(view.LengthSquared()-1)>.01f||now<0){Clear();return;}
        if(tracking&&(previous>now||now>previous+.41))Clear();
        float open=Math.Clamp(sky,0,1);
        var right=Transform(UnitX,view);
        if(onDeck)head=0;
        else if(tracking&&route!=null)
        {
            // These are the same double-support boundaries as Parade.Sample.
            // A delayed heel reaches a moving observer just once.
            for(int side=0;side<2;side++)
            {
                Foot(route,now,side,false);
                Foot(route,now,side,true);
            }
            for(int n=head-1;n>=0;n--)
            {
                var f=waiting[n];
                var v=f.AtPoint-eye;
                float d=v.Length();
                if(now-f.At>6.42){waiting[n]=waiting[--head];continue;}
                double t=f.At+d/(double)RailWitness.SoundSpeed;
                if(now<t)continue;
                waiting[n]=waiting[--head];
                float near=1/Sqrt(1+d*d/(335*335));
                float level=(f.Clip==2?.146f:.338f)*near*(.35f+.65f*open)*Math.Clamp((2040-d)/466,0,1);
                if(level>.0001f)Add(f.Clip,t,level,.713f*Dot(v,right)/Max(1,d),d);
            }
        }
        previous=now;
        tracking=true;
        if(w==null||!w.Active||(w.Allowed&Signs.Muzzle)==0)return;
        int serial=w.Shot.Number;
        if(serial!=number){soil=dust=false;number=serial;}
        float metres=Distance(w.Shot.Origin,eye);
        float gain=.2f+.8f/Sqrt(1+metres*metres/(515*515));
        double arrival=w.Shot.Time+metres/(double)Concussion.ThroughGround;
        if(!soil&&now>=arrival)
        {
            soil=true;
            if(now-arrival<=.41)Add(GroundVoices.Soil,arrival,.32f*gain*(.9f+.1f*open),0,metres);
        }
        if(!dust&&w.Report.Heard)
        {
            dust=true;
            if(w.Report.Age<=.41f)Add(GroundVoices.Sand,now-w.Report.Age,.293f*gain*open,0,metres);
        }
    }
}
