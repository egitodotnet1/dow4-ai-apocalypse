using System;
using System.Numerics;
using Princeps.Transit;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// The animation used to solve a live shot is also presented to the renderer.
// This keeps an unseen soldier's geometry independent of the camera and LOD.
internal sealed class SkyHold
{
    PoseKey[] pose;
    InfantrySkin kit;
    float age,weight;
    long life;
    Vector3 previous;
    bool clock;
    internal Vector3 Axis {get;private set;}
    internal float Strength=>weight*weight*(3-2*weight);
    internal int Adjustments;

    internal void Lower(float dt,bool gone=false)
    {
        if(gone){weight=age=0;clock=false;return;}
        weight=Max(0,weight-dt*5.65f);
        if(weight==0)age=0;
    }

    internal void Blend(InfantryMotion motion)
    {
        if(weight<=0||kit!=motion.Skin||motion.Fall>0)return;
        float u=Strength;
        var bones=motion.Bones;
        for(int i=0;i<pose.Length;i++)bones[i]=u>=1?pose[i]:PoseKey.Mix(bones[i],pose[i],u);
    }

    static float Smooth(float t)=>t*t*(3-2*t);
    void Burst()
    {
        float start=kit.Regular?0:.52f;
        float length=kit.Regular?kit.Takes[(int)ActionTake.Shoot].Length:1.24f;
        float seam=Min(.115f,length*.21f);
        float period=length-seam;
        float t=age%period;
        kit.Evaluate(ActionTake.Shoot,start+t,pose);
        if(t<seam)kit.Evaluate(ActionTake.Shoot,start+period+t,pose,1-Smooth(t/seam));
    }

    internal AirOperator Set(Marine m,Regiment models,DeckFrame frame,float dt,in AirMark prior)
    {
        Vector3 eyes=frame.Project(m.Sight);
        if(life!=m.Life)
        {
            life=m.Life;
            kit=m.Native>0&&m.Side>0?models.Cadian:models.Get(m.Side);
            if(pose==null||pose.Length!=kit.Joints)pose=new PoseKey[kit.Joints];
            Lower(0,true);
        }
        var spin=Quaternion.Normalize(frame.Turn*Quaternion.CreateFromAxisAngle(UnitY,m.Facing));
        Vector3 speed=clock&&dt>0?(eyes-previous)/dt:Zero;
        clock=true;previous=eyes;
        AirOperator man=new(m.Life,m.Slot,m.Side,eyes,spin,speed,true,false);
        if(!AirGuard.Solve(man,prior,out var look,out _)||m.Reload>.18f)
        {
            Lower(dt);
            return man;
        }

        // Turn the body first. Don't wrench an arm backwards to face another
        // aircraft, and don't start a shot before both hands are in place.
        var inverse=Quaternion.Conjugate(spin);
        var local=Transform(look,inverse);
        float side=Atan2(local.X,local.Z);
        if(Abs(side)>.53f&&local.Y*local.Y<.999f)
        {
            Lower(dt);
            return man;
        }
        weight=Min(1,weight+dt*4.65f);
        age+=dt;
        var gun=GunFit.Read(kit.Joints,m.Shots);
        Vector3 feet=frame.Project(m.Feet);
        var trial=man;
        bool settled=false;
        for(int i=0;i<4;i++)
        {
            Burst();
            RiflePose.Bear(pose,gun,local);
            Axis=Normalize(Transform(gun.Front(pose),spin));
            var origin=feet+Transform(gun.End(pose),spin);
            trial=man with {Muzzle=origin};
            Adjustments++;
            if(!AirGuard.Solve(trial,prior,out look,out _))break;
            if(DistanceSquared(look,Axis)<.00004f*.00004f){settled=true;break;}
            local=Transform(look,inverse);
        }
        return trial with {Loaded=m.Loaded&&weight>=1&&settled};
    }
}
