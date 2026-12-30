using System;
using System.IO;
using UnityEngine;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Princeps.Field;
using Princeps.Sunreach;
using V=System.Numerics.Vector3;
using static Princeps.Sunreach.Metric;
using static System.MathF;

namespace Princeps.Ground;

// Source events come from the same accepted discharges as the damage test.
// Nearby voices follow the moving hull. The listener and global mixer stay with DW4.
internal sealed class Fusillade
{
    readonly AudioClip[] bank=new AudioClip[11];
    readonly AudioSource[] guns=new AudioSource[Boarders.Slots-1];
    readonly int[] previous=new int[Boarders.Slots-1];
    readonly float[] due=new float[Boarders.Slots-1],weight=new float[Boarders.Slots-1];
    readonly int[] choice=new int[Boarders.Slots-1];
    readonly Transform[] mounts=new Transform[Boarders.Slots-1];
    float crowd;
    bool listening;
    internal int Local,Outdoor,Hidden,OutOfRange,Events;
    internal float MaximumGain;
    internal Fusillade(Objects store,int layer)
    {
        using var data=new BinaryReader(ChargeBank.Open());
        if(System.Text.Encoding.ASCII.GetString(data.ReadBytes(8))!="SNRGUN01"||
            data.ReadInt32()!=48000||data.ReadInt32()!=bank.Length)
            throw new InvalidDataException("Small arms voices");
        for(int i=0;i<bank.Length;i++)
        {
            int size=data.ReadInt32();
            if(size<3072||size>240000)throw new InvalidDataException("Small arms length");
            var raw=data.ReadBytes(2*size);
            if(raw.Length!=2*size)throw new EndOfStreamException();
            float[] decoded=new float[size];
            for(int j=0;j<size;j++)decoded[j]=BitConverter.ToInt16(raw,j*2)/32768f;
            var clip=store.Keep(AudioClip.Create("Section "+i,size,1,48000,false));
            Il2CppStructArray<float> wave=decoded;
            if(!clip.SetData(wave,0))throw new InvalidDataException("Section cue "+i);
            bank[i]=clip;
        }
        if(data.BaseStream.Position!=data.BaseStream.Length)throw new InvalidDataException("Trailing gun data");
        for(int i=0;i<guns.Length;i++)
        {
            var go=store.Make("Squad muzzle "+i,layer);
            mounts[i]=go.transform;
            var source=guns[i]=go.AddComponent<AudioSource>();
            source.playOnAwake=false;
            source.spatialBlend=.96f;
            source.dopplerLevel=0;
            source.priority=139;
            source.rolloffMode=AudioRolloffMode.Linear;
            // Occlusion and gain are already evaluated at each launch.
            source.minDistance=85;source.maxDistance=95;
            source.volume=1;
        }
    }

    internal bool Personal(AudioSource channel,Runner man)
    {
        int slot=man.Gun switch
        {
            Weapon.Sniper=>5+((man.Shots-1)&1),
            Weapon.Pistol=>7+((man.Shots-1)&3),
            _=>-1
        };
        if(slot<0)return false;
        channel.PlayOneShot(bank[slot],slot<7?.76f:.58f);
        Local++;
        return true;
    }

    internal void Pause(bool pause)
    {
        if(!listening)return;
        foreach(var gun in guns){if(pause)gun.Pause();else gun.UnPause();}
    }

    internal void Tick(BoardingParty squad,V eye,bool active,float dt)
    {
        if(!active)
        {
            if(!listening)return;
            for(int i=0;i<guns.Length;i++){guns[i].Stop();weight[i]=0;}
            listening=false;crowd=0;
            return;
        }
        var field=squad.Field;
        var clock=field.Infantry.Time;
        var deck=field.City.Frame;
        crowd*=Exp(-6.25f*dt);
        for(int i=0;i<guns.Length;i++)
        {
            var view=squad.Men[i];
            var m=view.Soldier;
            bool fired=listening&&m.Shots!=previous[i];
            previous[i]=m.Shots;
            if(!view.Shown||view.Seated){weight[i]=0;continue;}
            var tip=view.Muzzle;
            mounts[i].position=Point(tip);
            if(fired)
            {
                Events++;
                float distance=V.Distance(tip,eye);
                if(distance>63){OutOfRange++;continue;}
                var delta=deck.Recover(eye)-m.Sight;
                float range=delta.Length();
                bool covered=range>.25f&&field.City.Hull.Trace(m.Sight,delta/range,range,.008f)<range-.09f;
                if(covered)Hidden++;
                float falloff=1/(1+distance*.069f+distance*distance*.0019f);
                float gain=(m.Side>0?.375f:.445f)*falloff*(covered?.235f:1)/Sqrt(1+crowd*.56f);
                weight[i]=gain;
                crowd+=falloff;
                // Never let an additional report overwrite an unheard one.
                due[i]=clock+Min(.10f,range/343f);
                choice[i]=m.Side>0?2+(m.Shots+i)%3:((m.Shots+i/2)&1);
            }
            if(weight[i]<=0||clock<due[i])continue;
            var channel=guns[i];
            channel.pitch=1+.017f*((m.Shots*7+i)%5-2);
            channel.PlayOneShot(bank[choice[i]],weight[i]);
            MaximumGain=Max(MaximumGain,weight[i]);
            Outdoor++;weight[i]=0;
        }
        listening=true;
    }
}
