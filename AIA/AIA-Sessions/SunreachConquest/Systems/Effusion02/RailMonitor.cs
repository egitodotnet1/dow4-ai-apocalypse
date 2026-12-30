using System;
using System.IO;
using System.Numerics;
using static System.MathF;

namespace Princeps.Transit;

// Private numerical listening desk. No native code or IO after construction.
// Follows the same seven source decisions, PCM, trigger offsets and cutoff
// changes. A simple low-pass models the listener, not the Unity DSP backend.
public sealed class RailMonitor
{
    public const int Rate=RailPCM.Rate;
    public const string Key=RailRooms.Key;
    readonly RailRooms bank;
    readonly RailArrival mix=new();
    readonly Cursor[] tracks=new Cursor[RailArrival.Count];
    struct Cursor
    {
        internal int Serial,At;
        internal float Left,Right,LoudL,LoudR;
    }

    public int Starts{get;private set;}
    public int Reports{get;private set;}
    internal ReadOnlySpan<RailCue> Voices=>mix.Voices;

    public RailMonitor(Func<string,Stream> load):this(RailRooms.Prepare(load)){}
    public RailMonitor(RailRooms sources)=>bank=sources??throw new ArgumentNullException(nameof(sources));

    public void Clear()
    {
        Array.Clear(tracks);
        mix.Clear();
    }

    // Call at the start of a simulation interval. The caller supplies that
    // interval's exact stereo span. A pause writes silence without seeking.
    public void Fill(Span<float> interleaved,RailWitness w,Quaternion gaze,float sky,float volume,bool pause=false)
    {
        if((interleaved.Length&1)!=0)throw new ArgumentException("Stereo pairs required");
        interleaved.Clear();
        if(w==null||!w.Active&&w.Charge<=0){Clear();return;}
        mix.Resolve(w,gaze,sky,volume);
        int frames=interleaved.Length/2;
        for(int i=0;i<tracks.Length;i++)
        {
            ref var cursor=ref tracks[i];
            ref readonly var cue=ref mix.Voices[i];
            if(cue.Instance==0){cursor=default;continue;}
            if(pause||frames==0)continue;
            int width=RailRooms.Width(cue.Clip);
            var samples=bank.Clips[cue.Clip];
            float angle=(cue.Pan+1)*(.25f*PI);
            float left=cue.Volume*(width==1?Cos(angle):1);
            float right=cue.Volume*(width==1?Sin(angle):1);
            if(cursor.Serial!=cue.Instance)
            {
                cursor=new Cursor{Serial=cue.Instance,At=cue.Start, LoudL=left,LoudR=right};
                Starts++;
                if(i==1)Reports++;
            }
            int remaining=MinInt(frames,samples.Length/width-cursor.At);
            float rate=1-Exp(-Tau*cue.Hz/Rate);
            int ramp=MinInt(144,frames);
            float dl=(left-cursor.LoudL)/ramp,dr=(right-cursor.LoudR)/ramp;
            for(int j=0;j<remaining;j++,cursor.At++)
            {
                int n=cursor.At*width;
                cursor.Left+=rate*(samples[n]-cursor.Left);
                cursor.Right+=rate*(samples[n+width-1]-cursor.Right);
                if(j<ramp){cursor.LoudL+=dl;cursor.LoudR+=dr;}
                interleaved[j*2]+=cursor.Left*cursor.LoudL;
                interleaved[j*2+1]+=cursor.Right*cursor.LoudR;
            }
            cursor.LoudL=left;cursor.LoudR=right;
        }
    }
    static int MinInt(int a,int b)=>a<b?a:b;
}
