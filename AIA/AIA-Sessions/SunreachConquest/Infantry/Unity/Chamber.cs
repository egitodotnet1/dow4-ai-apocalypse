using System;
using Princeps.Field;
using UnityEngine;
using Q=System.Numerics.Quaternion;
using V=System.Numerics.Vector3;

namespace Princeps.Ground;

internal sealed partial class Training
{
    // Two pooled cases accommodate successive pistol shots. No colliders, rigidbodies or damage hooks.
    sealed class Brass
    {
        internal Transform Part;
        internal Ejection Motion;
        internal float Born;
        internal V Last;
    }
    readonly Brass[] casings=new Brass[2];
    Runner source;
    float sparked=-10,pushed=-10;
    int sequence;
    bool delayed;
    Material heat;
    Weapon mode;
    Transform muzzle;
    void PrepareGun()
    {
        for(int i=0;i<casings.Length;i++)
        {
            var brass=Puppet.Sight(owned,layer,root.transform,Furniture.Case(),"spent case "+i);
            brass.SetActive(false);
            casings[i]=new Brass{Part=brass.transform,Born=-10};
        }
        var fire=flash.GetComponent<Renderer>();
        fire.receiveShadows=false;
        fire.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
        heat=fire.sharedMaterial;
    }
    void ForgetRound()
    {
        source=null;
        delayed=false;
        muzzle=null;
        lastShot=sparked=pushed=-10;
        flash.SetActive(false);
        foreach(var slot in casings) if(slot?.Part) slot.Part.gameObject.SetActive(false);
    }
    void LightUp(Weapon kit,Vector3 at,Quaternion angle,float stamp)
    {
        mode=kit;sparked=stamp;
        Color emission=kit switch
        {
            Weapon.Plasma=>new Color(174,2125,3850,1),
            Weapon.Lasgun=>new Color(3820,142,15,1),
            Weapon.Bolter=>new Color(4420,1105,79,1),
            _=>new Color(3210,1520,420,1)
        };
        heat.SetColor("_EmissiveColor",emission);
        flash.transform.SetPositionAndRotation(at,angle*Quaternion.AngleAxis(sequence*137.5f,Vector3.forward));
        flash.SetActive(true);
    }
    internal void Sidearm(Runner player,Transform gun)
    {
        if(source!=player) ForgetRound();
        source=player;
        sequence++;
        muzzle=gun;
        delayed=true;pushed=player.Age+.035f;
        LightUp(Weapon.Bolter,gun.TransformPoint(Paired.Nozzle.U()),gun.rotation,player.Age);
    }
    void ThrowCase(Runner r)
    {
        V port;
        Q turn;
        if(muzzle)
        {
            port=muzzle.TransformPoint(new Vector3(.060f,.164f,.106f)).N();
            var q=muzzle.rotation;
            turn=new(q.x,q.y,q.z,q.w);
        }
        else
        {
            port=r.ToWorld(r.Rifle.Apply(new V(.057f,.113f,.079f)));
            turn=r.Facing*r.Rifle.Turn;
        }
        var free=casings[sequence%casings.Length];
        var motion=V.Transform(new V(0,0,Math.Min(r.Speed.Length(),r.GroundSpeed)),r.Facing);
        if(r.Speed.LengthSquared()>.01f) motion=V.Normalize(r.Speed)*Math.Min(r.Speed.Length(),Math.Max(1,r.GroundSpeed));
        free.Motion=Ejection.At(port,turn,motion,sequence);
        free.Last=port;free.Born=r.Age;
        free.Part.gameObject.SetActive(true);
        if(Record.Inspect) Record.Event("brass",$"index={sequence} mode={mode} port={port}");
    }
    void Discharge(Runner r,Shot shot)
    {
        sequence++;muzzle=null;
        delayed=Ejection.Throws(r.Gun);
        pushed=r.Age+(r.Gun==Weapon.Sniper?.166f:.052f);
        LightUp(r.Gun,shot.From.U(),Quaternion.LookRotation(shot.Direction.U(),Vector3.up),r.Age);
    }
    internal bool BrassVisible(Runner r)
    {
        if(source!=r || r.View.Shoulder || r.Aim>.7f) return false;
        foreach(var slot in casings)
            if(slot.Part.gameObject.activeSelf && r.Age-slot.Born>.076f && r.Age-slot.Born<.14f) return true;
        return false;
    }
    void Spent(Runner r)
    {
        if(r.Loading || !r.Equipped || !muzzle && mode!=r.Gun) delayed=false;
        if(delayed && r.Age>=pushed)
        {
            delayed=false;
            if(!muzzle || muzzle.gameObject.activeInHierarchy) ThrowCase(r);
        }
        if(flash.activeSelf)
        {
            float scale=Ejection.Light(r.Age-sparked);
            if(scale<=0 || r.Aim>.8f && !r.View.Shoulder && mode==Weapon.Sniper) flash.SetActive(false);
            else
            {
                float strength=mode switch { Weapon.Lasgun=>.34f,Weapon.Plasma=>.76f,Weapon.Bolter=>1.22f,_=>1f };
                if(muzzle) flash.transform.position=muzzle.TransformPoint(Paired.Nozzle.U());
                else flash.transform.position=r.Muzzle.U();
                flash.transform.localScale=Vector3.one*(scale*strength);
            }
        }
        foreach(var slot in casings)
        {
            if(!slot.Part.gameObject.activeSelf) continue;
            float age=r.Age-slot.Born;
            var pose=slot.Motion.Position(age);
            var delta=pose.Shift-slot.Last;
            float d=delta.Length();
            if(age<0 || age>=Ejection.Lifetime || d>.001f && area.Reach(slot.Last,delta/d,d,.0075f)<d-.001f)
            {
                slot.Part.gameObject.SetActive(false);
                continue;
            }
            slot.Part.SetPositionAndRotation(pose.Shift.U(),pose.Turn.U());
            slot.Last=pose.Shift;
        }
    }
}
