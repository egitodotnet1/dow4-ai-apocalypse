using System;
using System.IO;
using System.Runtime.CompilerServices;
using static System.MathF;

namespace Princeps.Transit;

// The five original 48 kHz clips are unmodified. Two short responses are
// generated once from the approved dry discharge. The stereo responses
// never contain an impact, a target, the pilot's pose or an object location.
public sealed class RailRooms
{
    public const string Key="Rail.sfx";
    internal const int Valley=5,Transport=6;
    internal const int Decay=312000,Inside=211200;
    internal readonly float[][] Clips=new float[7][];
    internal static int Width(int clip)=>clip>=Valley?2:1;
    internal static int Frames(int clip)=>clip==Valley?Decay:clip==Transport?Inside:RailPCM.Samples[clip];
    public static RailRooms Prepare(Func<string,Stream> load)
    {
        ArgumentNullException.ThrowIfNull(load);
        using var input=load(Key);
        return new RailRooms(input);
    }
    public RailRooms(Stream input)
    {
        RailPCM.Read(input,(i,a)=>Clips[i]=a);
        var report=Clips[(int)ReportClip.Cannon].AsSpan(RailPCM.Marker);
        Clips[Valley]=Response(report,false);
        Clips[Transport]=Response(report,true);
    }

    struct Delay
    {
        readonly float[] history;
        readonly float feedback,brightness;
        int cursor;
        float low;
        internal Delay(int count,float seconds,float bandwidth)
        {
            history=new float[count];
            feedback=Pow(.001f,count/(seconds*RailPCM.Rate));
            brightness=1-Exp(-Tau*bandwidth/RailPCM.Rate);
            cursor=0;low=0;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal float Pull()
        {
            low+=brightness*(history[cursor]-low);
            return low*feedback;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Store(float value)
        {
            history[cursor]=value;
            if(++cursor==history.Length)cursor=0;
        }
    }

    // Damped lossless scattering matrix with four incommensurate delays.
    // A shared low-frequency response anchors the blast. Offset, diffuse
    // returns provide width without assigning a bearing to a hidden contact.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static float[] Response(ReadOnlySpan<float> dry,bool inside)
    {
        int n=inside?Inside:Decay;
        var pair=new float[2*n];
        int predelay=inside?113:1296;
        float seconds=inside?.45f:3.82f;
        float band=inside?1780:3340;
        var a=new Delay(inside?353:3011,seconds,band);
        var b=new Delay(inside?523:4493,seconds,band*.84f);
        var c=new Delay(inside?797:7151,seconds,band*1.11f);
        var d=new Delay(inside?1031:9829,seconds,band*.72f);
        float fast=0,slow=0,body=0,peak=0;
        float roll=1-Exp(-Tau*(inside?910:2810)/RailPCM.Rate);
        float bass=1-Exp(-Tau*(inside?132:205)/RailPCM.Rate);
        float sub=1-Exp(-Tau*32/RailPCM.Rate);
        for(int i=predelay;i<n;i++)
        {
            int k=i-predelay;
            float signal=k<dry.Length?dry[k]:0;
            fast+=roll*(signal-fast);
            body+=bass*(signal-body);
            slow+=sub*(body-slow);
            // Once the input has ended, discard inaudible residuals well
            // below the 16-bit source. Do not leave a denormal pole ringing.
            if(k>=dry.Length && (k&31)==0)
            {
                if(Abs(fast)<1e-22f)fast=0;
                if(Abs(body)<1e-22f)body=0;
                if(Abs(slow)<1e-22f)slow=0;
            }
            float low=body-slow;
            float tap=(fast-body)*.74f+low*1.36f;
            float p=a.Pull(),q=b.Pull(),r=c.Pull(),s=d.Pull();
            float u=p+q,v=p-q,w=r+s,x=r-s;
            a.Store((u+w)*.5f+.67f*tap);
            b.Store((v+x)*.5f+.42f*tap);
            c.Store((u-w)*.5f-.38f*tap);
            d.Store((v-x)*.5f+.49f*tap);
            float swell=inside?1.64f*low+.18f*(fast-body):.32f*low;
            float left=swell+p*.86f+q*.24f-r*.65f-s*.34f;
            float right=swell+p*.23f+q*.79f+r*.33f+s*.88f;
            float fade=Min(1f,Min(k/(inside?52f:550f),(n-i-1)/(inside?6000f:19200f)));
            float f=fade*fade*(3-2*fade);
            pair[2*i]=left*f;
            pair[2*i+1]=right*f;
            peak=Max(peak,Max(Abs(pair[2*i]),Abs(pair[2*i+1])));
        }
        if(!(peak>.001f&&float.IsFinite(peak)))throw new InvalidDataException("Silent report response");
        float gain=(inside?.43f:.45f)/peak;
        for(int i=0;i<pair.Length;i++)pair[i]*=gain;
        return pair;
    }
}
