using System;
using KingArt.BattleLib;
using Princeps.Field;
using UnityEngine;

namespace Princeps.Ground;

// Read the selected member only. Never write to a game transform, alter an
// animation state or change time. Release all bone references on unbind.
internal sealed partial class Control
{
    Transform sourceModel,triggerHand,foreHand,backbone;
    Runner sourceOwner;
    int motionMember=-1;
    bool noPose;
    float nextRig,poseNote;
    Transform rightHeel,leftHeel,rightShin,leftShin;
    float nextFeet,heelNote;
    void ReadLegs(Runner r,Quaternion q,Vector3 origin,float dt)
    {
        if(Time.unscaledTime>=nextFeet && (!rightHeel || !leftHeel || !rightShin || !leftShin))
        {
            nextFeet=Time.unscaledTime+.29f;
            foreach(var skin in sourceModel.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if(!skin || !skin.enabled || skin.name!="ModKit infantry "+Identifier)continue;
                var palette=skin.bones;
                if(palette==null || palette.Length<=122)continue;
                Transform Get(int i,string label)
                {
                    var t=palette[i];
                    return t && t.name==label?t:null;
                }
                rightShin=Get(109,"R_knee_JNT");
                rightHeel=Get(111,"R_ankle_JNT");
                leftShin=Get(120,"L_knee_JNT");
                leftHeel=Get(122,"L_ankle_JNT");
                break;
            }
        }
        if(!rightHeel || !leftHeel || !rightShin || !leftShin)
        {
            r.ReadStep(default,dt);
            return;
        }
        System.Numerics.Vector3 At(Transform t)=>(q*(t.position-origin)).N();
        var joints=new LegCycle(At(rightHeel),At(leftHeel),At(rightShin),At(leftShin));
        r.ReadStep(joints,dt);
        if(Record.Inspect && Time.unscaledTime>=heelNote)
        {
            heelNote=Time.unscaledTime+.072f;
            Record.Event("legTransfer",FormattableString.Invariant($"member={member} t={r.Age:F3} pace={r.GroundSpeed:F3} valid={joints.Valid} blend={r.NativeStride:F4}"));
        }
    }

    void ReleaseHands()
    {
        sourceOwner?.UnitHands.Clear();
        sourceOwner?.ReleaseStep();
        rightHeel=leftHeel=rightShin=leftShin=null;
        nextFeet=0;
        sourceModel=triggerHand=foreHand=backbone=null;
        sourceOwner=null;
        motionMember=-1;
        noPose=false;
        nextRig=0;
    }

    void BindHands(Runner player)
    {
        var system=Battle.PuppetSystem?.TryCast<Assets.Code.Gameplay.RunAndGunSystem>();
        if(system==null || !system._entityIdToVisualPuppet.TryGetValue(member,out var actor) ||
           actor==null || actor.EntityId!=member || actor.UnitEntityId!=Id || actor._model==null)return;
        var origin=actor._model.transform;
        if(!origin || !origin.gameObject.activeInHierarchy)return;
        if(sourceModel && sourceModel.Pointer==origin.Pointer && triggerHand && foreHand)return;
        ReleaseHands();
        sourceOwner=player;
        motionMember=member;
        sourceModel=origin;
        Transform rear=null,front=null;
        foreach(var bone in origin.GetComponentsInChildren<Transform>(true))
        {
            if(!bone)continue;
            switch(bone.name)
            {
                case "spline03_JNT":backbone=bone;break;
                case "R_hand_JNT":rear=bone;break;
                case "L_hand_JNT":front=bone;break;
                case "eff_R_hand":triggerHand=bone;break;
                case "eff_L_hand":foreHand=bone;break;
            }
        }
        if(!triggerHand || !foreHand){triggerHand=rear;foreHand=front;}
        Record.Event("poseFeed",$"id={Id} member={member} model={origin.name} rear={triggerHand?.name} front={foreHand?.name}");
    }

    internal void AnimateMember(Runner player,float seconds)
    {
        if(!Bound || Mounted || Pending || !LocalRifle || member<0)
        {
            if(sourceOwner!=null)ReleaseHands();
            return;
        }
        if(member!=motionMember || sourceOwner!=player)
        {
            ReleaseHands();
            motionMember=member;
            sourceOwner=player;
        }
        if(noPose)return;
        try
        {
            if(Time.unscaledTime>=nextRig)
            {
                BindHands(player);
                nextRig=Time.unscaledTime+(sourceModel?.gameObject.activeInHierarchy==true?1f:.15f);
            }
            if(!sourceModel || !triggerHand || !foreHand || !sourceModel.gameObject.activeInHierarchy)
            {
                player.UnitHands.Sample(seconds,default);
                player.ReadStep(default,seconds);
                return;
            }
            var q=Quaternion.Inverse(sourceModel.rotation);
            var at=sourceModel.position;
            var right=(q*(triggerHand.position-at)).N();
            var left=(q*(foreHand.position-at)).N();
            var chest=backbone?(q*(backbone.position-at)).N():default;
            player.UnitHands.Sample(seconds,new Hands(right,left,chest));
            ReadLegs(player,q,at,seconds);
            if(Record.Inspect && Time.unscaledTime>=poseNote)
            {
                poseNote=Time.unscaledTime+.032f;
                var h=player.UnitHands;
                Record.Event("transfer",FormattableString.Invariant($"member={member} t={player.Age:F4} speed={player.GroundSpeed:F3} run={player.Run:F3} ads={player.Aim:F3} reload={player.Reload:F3} valid={h.Mix:F4} use={player.HandWeight:F4} delta={h.Translation.X:F5},{h.Translation.Y:F5},{h.Translation.Z:F5} rotation={h.Angles.X:F5},{h.Angles.Y:F5},{h.Angles.Z:F5}"));
            }
        }
        catch(Exception ex)
        {
            ReleaseHands();
            motionMember=member;
            sourceOwner=player;
            noPose=true;
            Record.Fault("unit hand motion",ex);
        }
    }
}
