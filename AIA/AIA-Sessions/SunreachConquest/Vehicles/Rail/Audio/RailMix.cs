using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Numerics;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Transit;

internal enum ReportClip { Charge, Cannon, Sonic, Earth, Metal }

internal static class RailPCM
{
    internal const int Rate=48000,Frames=850032,Marker=3408;
    internal static readonly int[] Samples={230400,200112,66720,166080,186720};

    internal static void Read(Stream input,Action<int,float[]> accept)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(accept);
        using var zip=new ZLibStream(input,CompressionMode.Decompress,true);
        using var reader=new BinaryReader(zip,Encoding.UTF8,true);
        if(Encoding.ASCII.GetString(reader.ReadBytes(8))!="AIARAIL1"||
           reader.ReadInt32()!=Rate||reader.ReadInt32()!=Samples.Length)throw new InvalidDataException("Rail sound header");
        for(int i=0;i<Samples.Length;i++)
        {
            if(reader.ReadInt32()!=i||reader.ReadInt32()!=Samples[i]||
               reader.ReadInt32()!=(i==1?Marker:0))throw new InvalidDataException("Rail sound extent");
            var n=Samples[i];
            var bytes=reader.ReadBytes(n*2);
            if(bytes.Length!=2*n)throw new EndOfStreamException();
            var mono=new float[n];
            for(int j=0;j<n;j++)mono[j]=BitConverter.ToInt16(bytes,j*2)/32768f;
            accept(i,mono);
        }
        if(zip.ReadByte()!=-1)throw new InvalidDataException("Rail sound trailer");
    }
}

internal readonly record struct RailVoice(ReportClip Clip,int Instance,int Frame,float Volume,float Pan,float Hz);

// Four independent sources. The approaching charge is a continuous event.
// The other three are delayed exactly once, even if the listener moves.
internal sealed class RailMix
{
    internal readonly RailVoice[] Voices=new RailVoice[4];
    Vector3 ear,right;
    int spool;
    bool spinning;
    float previous,sky,level,headroom;

    internal void Clear()
    {
        Array.Clear(Voices,0,Voices.Length);
        spinning=false;
        previous=0;
    }

    void Place(int index,ReportClip clip,int stamp,Vector3 source,float age,float gain)
    {
        int first=clip==ReportClip.Cannon?RailPCM.Marker:0;
        int sample=first+(int)Round(age*RailPCM.Rate);
        if(sample<first||sample>=RailPCM.Samples[(int)clip]||!(gain>0))return;
        Vector3 delta=source-ear;
        float range=delta.Length();
        float pan=Dot(delta,right)/Max(1,range)*(.415f+.492f*sky);
        float distance=Math.Clamp(range/1350,0,1);
        float cutoff=1220+sky*sky*16600;
        cutoff*=1-.635f*distance;
        float volume=level*gain*(.82f+.18f*sky);
        float ceiling=clip switch
        {
            ReportClip.Cannon=>.583f,
            ReportClip.Charge=>.724f,
            ReportClip.Sonic=>.808f,
            _=>.784f
        };
        headroom+=ceiling*volume;
        Voices[index]=new(clip,stamp,sample,volume,pan,cutoff);
    }

    void Listen(int index,ReportClip clip,int number,in RailFront sound,float scale)
    {
        if(sound.Heard)Place(index,clip,number,sound.Source,sound.Age,sound.Gain*scale);
    }

    internal void Resolve(RailWitness w,Quaternion gaze,float outside,float volume)
    {
        if(w==null||!Steering.Unit(gaze)||!float.IsFinite(outside)||!(volume>0&&float.IsFinite(volume)))
        {
            Clear();
            return;
        }
        Array.Clear(Voices,0,Voices.Length);
        level=Min(1,volume);
        sky=Math.Clamp(outside,0,1);
        headroom=0;
        ear=w.Eye;
        right=Transform(UnitX,Quaternion.Normalize(gaze));
        if(w.Charge>0)
        {
            if(!spinning||w.Charge+.0001f<previous)++spool;
            spinning=true;
            previous=w.Charge;
        }
        else if(!w.Active||(w.Allowed&Signs.Muzzle)==0||w.Report.Heard)spinning=false;
        if(spinning)
        {
            // On discharge let just the previously heard charge travel the
            // remaining distance. Cancellation and lost permission stop it.
            Vector3 at=w.Active?w.Shot.Origin:w.Origin;
            float distance=Distance(at,ear);
            float elapsed=w.Active?RailControl.Windup+w.Age:w.Charge*RailControl.Windup;
            float heard=elapsed-distance/RailWitness.SoundSpeed;
            float gain=Math.Clamp((1540-distance)/380,0,1)/Sqrt(1+distance*distance/(168*168));
            if(heard>=0&&heard<RailControl.Windup)
                Place(0,ReportClip.Charge,spool,at,heard,gain*.53f);
        }
        if(!w.Active)return;
        int number=w.Shot.Number;
        Listen(1,ReportClip.Cannon,number,w.Report,1);
        Listen(2,ReportClip.Sonic,number,w.Passage,.62f);
        bool metal=w.Material is ImpactKind.Metal or ImpactKind.Track;
        Listen(3,metal?ReportClip.Metal:ReportClip.Earth,number,w.Collision,.65f);
        if(headroom<=.91f)return;
        float factor=.91f/headroom;
        for(int i=0;i<Voices.Length;i++)Voices[i]=Voices[i] with {Volume=Voices[i].Volume*factor};
    }
}
