using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using Princeps.Transit;
using static System.MathF;

namespace Princeps.Sunreach;

internal sealed class DescentBook
{
    internal sealed class Set
    {
        internal readonly InfantrySkin.Cycle[] Takes=new InfantrySkin.Cycle[4];
        internal readonly int Joints;
        internal Set(BinaryReader reader,int joints)
        {
            Joints=reader.ReadInt32();
            if(Joints!=joints)throw new InvalidDataException("Insertion armature");
            for(int k=0;k<4;k++)Takes[k]=new InfantrySkin.Cycle(reader,joints);
        }
        internal void At(int take,float seconds,Span<PoseKey> outPose,float amount=1)
        {
            if(amount<=0)return;
            var c=Takes[take];
            float key=Math.Clamp(seconds*30,0,c.Count-1);
            int a=(int)key,b=Math.Min(a+1,c.Count-1);
            for(int i=0;i<Joints;i++)
            {
                var p=PoseKey.Mix(c.Poses[a*Joints+i],c.Poses[b*Joints+i],key-a);
                outPose[i]=amount>=1?p:PoseKey.Mix(outPose[i],p,amount);
            }
        }
    }

    internal readonly Set Scion,Kommando,Cadian;
    internal DescentBook(Func<string,Stream> load)
    {
        using var bits=load("Descent.bin.z");
        using var zip=new ZLibStream(bits,CompressionMode.Decompress);
        using var r=new BinaryReader(zip);
        if(r.ReadUInt64()!=0x3130544e43534544UL)throw new InvalidDataException("Unknown airborne pose track");
        Scion=new Set(r,19);
        Kommando=new Set(r,33);
        Cadian=new Set(r,23);
        if(zip.ReadByte()!=-1)throw new InvalidDataException("Extra track after touchdown");
    }
    internal Set For(InfantrySkin rig)=>rig.Regular?Cadian:rig.Joints==19?Scion:Kommando;
}

internal sealed partial class InfantryMotion
{
    readonly PoseKey[] airborne,exitPose;
    bool withStride;
    internal void Takeoff(bool stride)
    {
        withStride=stride;
        if(stride)Bones.CopyTo(exitPose,0);
    }
    long lastJump;

    // Resolve into scratch, then blend once against the existing stride.
    // Pose keys use absolute pivots, preserving the imported rifle grips.
    internal void Parachute(DescentBook book,in DropFlight flight,float toLand)
    {
        var rig=book.For(Skin);
        lastJump=flight.Life;
        float t=flight.Age;
        rig.At(0,t,airborne);
        var hang=rig.Takes[2];
        if(flight.Side==1)
        {
            float u=flight.Inflation;
            rig.At(1,u*rig.Takes[1].Length,airborne,Smooth(u*4));
            if(u>.77f)
            {
                float h=Max(0,t-DropFlight.PullAt-DropFlight.FillTime*.77f);
                rig.At(2,Repeat(h,hang.Length),airborne,Smooth((u-.77f)/.23f));
            }
        }
        else if(t>.81f)
            rig.At(2,Repeat(t-.81f,hang.Length),airborne,Smooth((t-.81f)/.19f));
        if(toLand<.28f)rig.At(3,0,airborne,Smooth(1-toLand/.28f));
        // Keep the last running grip while the jump takes over. Blending
        // through a standing rest in mid-air flicks the weapon sideways.
        float show=withStride?Smooth(t/.205f):1;
        for(int k=0;k<Bones.Length;k++)Bones[k]=show>=1?airborne[k]:PoseKey.Mix(exitPose[k],airborne[k],show);
    }

    internal void Touch(DescentBook book,long life,float elapsed)
    {
        var rig=book.For(Skin);
        float duration=rig.Takes[3].Length;
        if(elapsed<0||elapsed>=duration)return;
        float u=Smooth(elapsed/.105f);
        bool heavy=Skin.Joints==33;
        float finish=Min(duration,heavy?.735f:.538f);
        float weight=Smooth((finish-elapsed)/(heavy?.40f:.332f));
        rig.At(3,elapsed,legs);
        for(int k=0;k<Bones.Length;k++)
        {
            var land=lastJump==life&&u<1?PoseKey.Mix(airborne[k],legs[k],u):legs[k];
            Bones[k]=PoseKey.Mix(Bones[k],land,weight);
        }
    }
}
