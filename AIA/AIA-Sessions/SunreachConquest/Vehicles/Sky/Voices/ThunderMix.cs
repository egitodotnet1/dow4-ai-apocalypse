using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

internal enum JetClip { Swoop, Near, Far, Thrust, Wind, Left, Right }
internal readonly record struct JetChannel(JetClip Key,int Instance,float Level,float Pitch,float Pan,float Filter);

internal static class ThunderBank
{
    internal const int Rate=32000;
    internal static readonly int[] Length={125039,107732,107734};

    internal static void Read(Stream input,Action<int,float[]> accept)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(accept);
        using var zip=new ZLibStream(input,CompressionMode.Decompress,true);
        using var r=new BinaryReader(zip,Encoding.UTF8,true);
        if(Encoding.ASCII.GetString(r.ReadBytes(8))!="AIAGUST1"||r.ReadInt32()!=Rate||r.ReadInt32()!=3)
            throw new InvalidDataException("Fighter sound bank");
        for(int i=0;i<Length.Length;i++)
        {
            int n=Length[i];
            if(r.ReadInt32()!=i||r.ReadInt32()!=n)
                throw new InvalidDataException("Fighter clip");
            var samples=new float[n];
            var raw=r.ReadBytes(n*2);
            if(raw.Length!=n*2)throw new EndOfStreamException();
            for(int j=0;j<n;j++)samples[j]=BitConverter.ToInt16(raw,j*2)/32768f;
            accept(i,samples);
        }
        if(zip.ReadByte()!=-1)throw new InvalidDataException("Fighter sound data");
    }
}

// One listener. Reconstruct the aircraft pose whose sound reaches that
// listener now. A course change never moves a previously fired muzzle.
internal sealed class ThunderMix
{
    internal const int Capacity=7;
    internal const float Sound=345f;
    internal readonly JetChannel[] Output=new JetChannel[Capacity];
    readonly record struct Mark(double Time,Vector3 Point,Vector3 Speed);
    struct Muzzle
    {
        internal int Stamp;
        internal JetClip Clip;
        internal Vector3 Spot;
        internal bool Waiting;
        internal float Age,Pitch;
    }
    readonly Mark[] trail=new Mark[512];
    readonly Muzzle[] fire=new Muzzle[4];
    int cursor,count,instance=2,beat,parity;
    double clock;
    float envelope,wait,tail;
    Vector3 right,ear,previous,listener;
    float sky,level,total;
    internal int Crossings {get;private set;}
    internal int Reports {get;private set;}
    internal int Capped {get;private set;}
    internal float Retard {get;private set;}
    internal bool Started=>count!=0;

    internal void Clear()
    {
        Array.Clear(Output,0,Output.Length);
        Array.Clear(fire,0,fire.Length);
        clock=0;
        cursor=count=beat=parity=0;
        wait=tail=envelope=Retard=0;
        listener=Zero;
    }
    internal void Fire(in Discharge shot,Signs allowed)
    {
        if((allowed&Signs.Muzzle)==0||!Sane(shot.Origin)||shot.Weapon is not (0 or 1)||shot.Radius!=0)return;
        int i=0;
        while(i<fire.Length&&fire[i].Stamp!=0)i++;
        if(i==fire.Length){Capped++;return;}
        bool heavy=shot.Weapon==1;
        fire[i]=new Muzzle{Stamp=++instance,Spot=shot.Origin,Waiting=true,
            Clip=heavy?JetClip.Near:(parity++&1)==0?JetClip.Left:JetClip.Right,
            Pitch=heavy?1:(parity&1)==0?.88f:.92f};
    }
    void Show(int i,JetClip key,int stamp,Vector3 source,float gain,float pitch,float radius)
    {
        var delta=source-ear;
        float range=delta.Length();
        float span=range/radius;
        float edge=Math.Clamp((1080-range)/286,0,1);
        float strength=gain*level*edge*(.61f+.39f*sky)/Sqrt(1+span*span);
        if(!(strength>.0012f))return;
        float pan=Dot(delta,right)/Max(1,range)*(.47f+.47f*sky);
        float frequency=(1240+sky*sky*16100)*(1-.71f*Math.Clamp(range/880,0,1));
        total+=strength;
        Output[i]=new(key,stamp,strength,pitch,pan,frequency);
    }
    Mark Last(int offset)=>trail[(cursor-1-offset)&511];
    double Gap(in Mark point)=>clock-point.Time-Distance(ear,point.Point)/Sound;

    bool Sample(out Vector3 position,out Vector3 velocity)
    {
        position=velocity=Zero;
        if(count<2||Gap(Last(count-1))<0)return false;
        int lo=0,hi=count-1;
        while(hi-lo>1)
        {
            int mid=(lo+hi)/2;
            if(Gap(Last(mid))<0)lo=mid;else hi=mid;
        }
        var a=Last(hi);var b=Last(lo);
        double left=Gap(a),rightGap=Gap(b);
        float f=(float)Math.Clamp(left/Math.Max(left-rightGap,1e-9),0,1);
        position=Lerp(a.Point,b.Point,f);
        velocity=Lerp(a.Speed,b.Speed,f);
        Retard=(float)(clock-a.Time-(b.Time-a.Time)*f);
        return true;
    }

    void Engine(float dt)
    {
        if(!Sample(out var source,out var velocity))return;
        float range=Distance(source,ear);
        var delta=source-ear;
        var n=delta/Max(range,1);
        float speed=velocity.Length();
        float power=Math.Clamp((speed-41)/32,0,1);
        float doppler=Math.Clamp((Sound+Dot(listener,n))/Max(230,Sound+Dot(velocity,n)),.72f,1.41f);
        float rear=Dot(velocity,n)/Max(1,speed);
        envelope=Ease(envelope,1,12,dt);
        float wind=Math.Clamp(1-range/880,0,1);
        Show(0,JetClip.Thrust,1,source,envelope*(.19f+.12f*power+.031f*rear),
            (.97f+.20f*power)*doppler,166);
        Show(1,JetClip.Wind,2,source,envelope*(.066f+.16f*wind),1.13f*doppler,132);
        var relative=velocity-listener;
        float time=-Dot(relative,delta)/Max(1,relative.LengthSquared());
        float passing=(delta+relative*time).Length();
        wait=Max(0,wait-dt);
        tail=Max(0,tail-dt);
        // The recorded sweep already falls in pitch. Let its peak meet
        // closest approach; reserve Doppler modulation for the steady loops.
        if(wait<=0&&time>1.34f&&time<=1.60f&&passing<257&&speed>42)
        {
            beat=++instance;
            wait=7;
            tail=(float)ThunderBank.Length[0]/ThunderBank.Rate;
            Crossings++;
        }
        if(tail>0)Show(2,JetClip.Swoop,beat,source,.42f,1,204);
    }

    void ReportsAt(float dt)
    {
        for(int i=0;i<fire.Length;i++)
        {
            ref var shot=ref fire[i];
            if(shot.Stamp==0)continue;
            float distance=Distance(ear,shot.Spot);
            if(shot.Waiting)
            {
                if(shot.Age<distance/Sound)
                {
                    shot.Age+=dt;
                    if(shot.Age>3.3f)shot=default;
                    continue;
                }
                if(shot.Clip==JetClip.Near&&distance>226)shot.Clip=JetClip.Far;
                shot.Waiting=false;
                shot.Age=0;
                ++Reports;
            }
            bool strong=shot.Clip is JetClip.Near or JetClip.Far;
            float span=strong?(float)ThunderBank.Length[(int)shot.Clip]/ThunderBank.Rate:.82f;
            if(shot.Age>=span){shot=default;continue;}
            Show(i+3,shot.Clip,shot.Stamp,shot.Spot,strong?.49f:.224f,shot.Pitch,strong?212:137);
            shot.Age+=dt;
        }
    }

    internal void Tick(float dt,Aircraft craft,bool audible,Vector3 position,Quaternion gaze,float outside,float volume)
    {
        if(!audible||!Sane(craft.Feet)||!Sane(craft.Velocity)||!Unit(craft.Rotation)||
           !Sane(position)||!Unit(gaze)||!float.IsFinite(dt+outside+volume)||dt<0||dt>.4f)
        {
            Clear();
            return;
        }
        if(dt==0)return;
        Array.Clear(Output,0,Capacity);
        if(count!=0&&(DistanceSquared(previous,position)>2500||
            DistanceSquared(craft.Feet,Last(0).Point)>2500))Clear();
        ear=position;
        right=Transform(UnitX,Quaternion.Normalize(gaze));
        level=Math.Clamp(volume,0,1);
        sky=Math.Clamp(outside,0,1);
        if(count!=0)
        {
            var target=Limit((position-previous)/dt,110);
            listener=Lerp(listener,target,1-Exp(-12*dt));
        }
        previous=position;
        total=0;
        clock+=dt;
        // Save at most 150 samples/s, keeping the full audible horizon.
        if(count==0||clock-Last(0).Time>=1d/150)
        {
            trail[cursor]=new(clock,craft.Feet,craft.Velocity);
            cursor=(cursor+1)&511;
            count=Math.Min(512,count+1);
        }
        Engine(dt);
        ReportsAt(dt);
        if(total<=.95f)return;
        float trim=.95f/total;
        for(int i=0;i<Capacity;i++)Output[i]=Output[i] with{Level=Output[i].Level*trim};
    }
}
