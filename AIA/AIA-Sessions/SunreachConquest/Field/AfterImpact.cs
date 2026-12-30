using System;
using Princeps.Sunreach;
using Princeps.Transit;
using UnityEngine;
using static Princeps.Sunreach.Metric;
using V=System.Numerics.Vector3;
using Q=System.Numerics.Quaternion;

namespace Princeps.Ground;

internal sealed partial class Session
{
    void AssembleWrecks(int layer)
    {
        westTracks.PrepareLoss(this,layer);
        eastTracks.PrepareLoss(this,layer);
        if(rail!=null)rail.FallenHull=RailLoss;
    }

    void RailLoss(RailShot shot)
    {
        var victim=shot.Side==1?eastTracks:westTracks;
        victim.Fall(shot.Impact,shot.Axis,true,shot.Key);
    }

    void ForgetWrecks()
    {
        westTracks?.Forget();
        eastTracks?.Forget();
    }

    void RetireWrecks()
    {
        if(rail!=null)rail.FallenHull=null;
        try{westTracks?.RetireWreck();}finally{eastTracks?.RetireWreck();}
    }

    void ShowWrecks(Camera lens,float dt)
    {
        if(!westTracks.Debris&&!eastTracks.Debris)return;
        var eye=Number(lens.transform.position);
        var rotation=Number(lens.transform.rotation);
        westTracks.Scatter(dt,eye,rotation);
        eastTracks.Scatter(dt,eye,rotation);
    }

    // Each observer may see the last known, physically destroyed hull only.
    // Debris is cosmetic. It never occupies a road, reveals the replacement
    // vehicle, casts a shadow or keeps the destroyed tank in the target list.
    sealed partial class Running
    {
        Transform fragments;
        ArmourLoss loss;
        Session owner;
        V place,middle,velocity;
        long observed;
        int starts,hidden,frames,peak;

        internal bool Debris=>loss?.Active==true;

        internal void PrepareLoss(Session session,int layer)
        {
            owner=session;
            try
            {
                fragments=Item(null,"Armour debris");
                fragments.gameObject.layer=layer;
                loss=new ArmourLoss(root,fragments,session.rail?.HasPlume==true?null:session.salvoFX?.Source,crew.Side<0,layer,1,
                                    KitFile.Open,session.Site.Ground.Terrain);
                Record.Event("breakup",$"mounted={crew.Side} pieces={loss.Meshes} plumes={loss.HasPlumes} whole={loss.HasPlates} plates={loss.PlateCount}");
            }
            catch(Exception e){Disable(e);}
        }

        bool Allowed()
        {
            if(owner==null||owner.paused||owner.armour==null||owner.Campaign.Match.Result!=Outcome.Open)
                return false;
            if(crew.Side>0)return true;
            return owner.WithinWatch(place)||owner.armour.SeesPlace(owner.column.West,place,middle)||
                   owner.rail?.Guns?.WatchingPlace(middle)==true;
        }

        void Remember()
        {
            if(loss==null)return;
            if(Debris)loss.Clear();
            observed=-((long)crew.Losses*8+(crew.Side>0?1:2));
            place=crew.Tank.State.Feet;
            middle=Encounters.AimAt(crew);
            velocity=crew.Tank.State.Velocity;
        }

        internal void Fall(V hit,V incoming,bool authorized,long key=0)
        {
            if(loss==null||crew.Active||crew.Losses<=0)return;
            try
            {
                long life=-((long)(crew.Losses-1)*8+(crew.Side>0?1:2));
                bool show=authorized&&Visible&&observed==life&&(key==0||life==key)&&Allowed();
                if(!loss.Launch(life,hit,incoming,velocity,show)){hidden++;return;}
                starts++;
                Record.Event("wreck",$"side={crew.Side} life={life} hit={Point(hit).ToString("F2")} parts={loss.Meshes} plume={loss.HasPlumes}");
            }
            catch(Exception e){Disable(e);}
        }

        internal void Scatter(float dt,V eye,Q rotation)
        {
            if(!Debris)return;
            try
            {
                loss.Tick(dt,eye,rotation,!crew.Active&&loss.LifeKey==observed&&Allowed());
                if(!Debris)return;
                peak=Math.Max(peak,loss.Cards);
                frames++;
            }
            catch(Exception e){Disable(e);}
        }

        internal void Forget()
        {
            observed=0;
            try{loss?.Clear();}
            catch(Exception e){Disable(e);}
        }

        void Disable(Exception e)
        {
            Record.Event("breakup","unavailable "+e.GetType().Name+" "+e.Message);
            RetireWreck();
        }

        internal void RetireWreck()
        {
            var fx=loss;
            owner=null;
            loss=null;
            try
            {
                if(fx!=null)
                {
                    Record.Event("breakup",$"side={crew.Side} starts={starts} held={hidden} frames={frames} peak={peak}");
                    fx.Dispose();
                }
            }
            finally
            {
                if(fragments)UnityEngine.Object.Destroy(fragments.gameObject);
                fragments=null;
            }
        }
    }
}
