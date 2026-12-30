using System;
using System.IO;
using UnityEngine;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Princeps.Field;
using Princeps.Sunreach;
using V=System.Numerics.Vector3;
using Q=System.Numerics.Quaternion;

namespace Princeps.Ground;

// Both recordings of an event start together. Walk through a door during a tail and the
// same pressure wave comes with you. No mixer, scene listener or global time changes.
internal sealed class DeckBeat
{
    readonly AudioSource air,metal;
    readonly AudioClip[] takes=new AudioClip[8];
    readonly bool[] raised=new bool[2];
    int shots,side;
    float sky,target,survey;
    double fall,blast;
    internal Q Basis {get;private set;}
    internal V Offset {get;private set;}
    internal int Impacts {get;private set;}
    internal int Reports {get;private set;}
    internal float Peak {get;private set;}
    internal float Sky=>sky;
    static readonly V[] gaps={V.UnitY,V.Normalize(new V(1,.42f,0)),V.Normalize(new V(-1,.42f,0)),
                             V.Normalize(new V(0,.42f,1)),V.Normalize(new V(0,.42f,-1))};

    static AudioSource Channel(GameObject root)
    {
        var s=root.AddComponent<AudioSource>();
        s.playOnAwake=false;
        s.dopplerLevel=0;
        s.spatialBlend=0;
        s.volume=0;
        return s;
    }

    internal DeckBeat(Objects owner,GameObject root)
    {
        air=Channel(root);
        metal=Channel(root);
        using var input=new BinaryReader(District.Resonance());
        if(System.Text.Encoding.ASCII.GetString(input.ReadBytes(8))!="F30KEEL1" ||
           input.ReadInt32()!=48000 || input.ReadInt32()!=takes.Length)throw new InvalidDataException("Hull bank");
        for(int i=0;i<takes.Length;i++)
        {
            int size=input.ReadInt32();
            if(size<2048||size>480000)throw new InvalidDataException("Hull cue size");
            var raw=input.ReadBytes(size*2);
            if(raw.Length!=size*2)throw new EndOfStreamException();
            float[] wave=new float[size];
            for(int j=0;j<size;j++)wave[j]=BitConverter.ToInt16(raw,2*j)/32768f;
            var clip=owner.Keep(AudioClip.Create("Keel "+i,size,1,48000,false));
            Il2CppStructArray<float> pcm=wave;
            if(!clip.SetData(pcm,0))throw new InvalidDataException("Hull cue "+i);
            takes[i]=clip;
        }
        if(input.BaseStream.Position!=input.BaseStream.Length)throw new InvalidDataException("Extra hull cues");
    }

    static float Air(District city,V eye)
    {
        // Two diagonals facing open air next to a doorway let in some high frequencies.
        float score=.065f;
        for(int i=0;i<gaps.Length;i++)
        {
            var d=city.Hull.Trace(eye,gaps[i],22,.03f);
            float reach=Math.Clamp((d-4f)/17.8f,0,1);
            score+=reach*reach*(i==0?.5f:.11f);
        }
        return Math.Clamp(score,.08f,.975f);
    }

    void Mix()
    {
        air.volume=sky;
        metal.volume=1-sky;
    }

    internal void Board(District city,Runner r,int count)
    {
        sky=target=Air(city,r.View.Position);
        survey=.12f;
        for(int i=0;i<2;i++)raised[i]=city.Route.Raised[i]>0;
        shots=count;
        fall=blast=city.Clock-4;
        Offset=V.Zero;
        Basis=city.Frame.Turn;
        Mix();
    }

    void Hit(int index,float gain,double clock)
    {
        // PlayOneShot leaves the previous shoe's pressure tail free to decay.
        air.PlayOneShot(takes[index*2],gain);
        metal.PlayOneShot(takes[index*2+1],gain);
        if(index==2)return;
        Record.Event("keel",$"time={clock:f3} kind={index} contact={Impacts} salvo={shots} sky={sky:f3} level={gain:f2}");
    }

    static float Wave(double seconds,float omega,float decay)
    {
        if(seconds>1.9||seconds<=0)return 0;
        float t=(float)seconds;
        return MathF.Sin(t*omega)*MathF.Exp(-t*decay);
    }

    internal void Tick(District city,Runner r,int count,float dt,bool railAudio)
    {
        double now=city.Clock;
        survey-=dt;
        if(survey<=0){survey=.12f;target=Air(city,r.View.Position);}
        sky+=(target-sky)*(1-MathF.Exp(-dt*5.4f));
        Mix();
        for(int i=0;i<2;i++)
        {
            bool lifting=city.Route.Raised[i]>0;
            if(lifting==raised[i])continue;
            raised[i]=lifting;
            if(lifting){Hit(2,.155f,now);continue;}
            fall=now;
            side=i==0?-1:1;
            Impacts++;
            Hit(i,.375f,now);
        }
        if(count>shots)
        {
            shots=count;
            Reports++;
            blast=now;
            // The structure still recoils when the delayed airborne report is separate.
            if(!railAudio)Hit(3,.43f,now);
        }

        // The rider inherits the entire deck translation. Only the residual upper-body
        // movement is damped for an optic or for the player's motion comfort preference.
        float strength=Math.Clamp(r.Shake,0,1)*(1-.87f*r.Aim);
        float heel=Wave(now-fall,16,5.9f);
        float sway=Wave(now-fall,8.6f,3.2f)*side;
        float kick=Wave(now-blast,21,7.8f);
        float heave=Wave(now-blast,11,4.6f);
        float weight=(.84f+.16f*sky)*strength;
        Offset=weight*(city.Frame.Up*(-.039f*heel-.018f*heave)
                +city.Frame.Right*(.012f*sway+.010f*kick)-city.Frame.Forward*(.012f*heel+.037f*kick));
        float pitch=weight*(.0039f*heel-.0053f*kick);
        float roll=weight*(.0035f*sway-.0028f*heave);
        Basis=Q.Normalize(city.Frame.Upright(1-.63f*strength)*Q.CreateFromYawPitchRoll(0,pitch,roll));
        Peak=Math.Max(Peak,Offset.Length());
    }
}
