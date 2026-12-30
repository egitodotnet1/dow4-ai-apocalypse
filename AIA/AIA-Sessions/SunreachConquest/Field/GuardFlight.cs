using System;
using Princeps.Transit;
using Princeps.Sunreach;
using UnityEngine;
using static Princeps.Sunreach.Metric;
using V=System.Numerics.Vector3;
using Q=System.Numerics.Quaternion;

namespace Princeps.Ground;

internal sealed partial class Session
{
    GuardFlight coverWing;

    // A guard pilot can sight an enemy on this pass. A late spark must
    // never identify his next target, a replacement or an unseen patrol.
    sealed class GuardFlight : IDisposable
    {
        readonly Session host;
        readonly Transform root;
        readonly ThunderVisual model;
        readonly ThunderSound audio;
        internal readonly FighterWatch Unit;
        FighterPhase prior;
        int lastSortie,lastLoss;
        float next;
        bool shown,audible;
        readonly record struct Line(V From,V To,int Victim,long Identity,int Flight);
        readonly Line[] history=new Line[12];
        int mark;
        internal GuardFlight(Session owner,int layer)
        {
            host=owner;
            root=Item(null,"Sunreach western air cover");
            root.gameObject.layer=layer;
            try
            {
                model=new ThunderVisual(root,layer,KitFile.Open,1);
                model.Clear();
                audio=new ThunderSound(root,owner.engines,KitFile.Open);
                using var raw=KitFile.Open(ThunderHull.Key);
                Unit=new FighterWatch(owner.armour,raw,owner.SafeAbove){Impact=Fired,Hurt=Hit};
                Record.Event("interceptor",$"loaded triangles={model.Triangles} draws={model.Draws} collision={Unit.Body.Triangles}");
            }
            catch{Dispose();throw;}
        }

        internal void Advance(float dt)
        {
            Unit.Tick(dt,true);
            var ship=Unit.Ship;
            float now=host.column.Time;
            if(!Unit.Present&&shown){shown=false;model.Clear();Silence();}
            if(prior==ship.Phase&&lastLoss==Unit.Down&&lastSortie==ship.Sorties&&now<next)return;
            next=now+9;prior=ship.Phase;lastLoss=Unit.Down;lastSortie=ship.Sorties;
            Record.Event("interceptor",$"time={now:f2} state={prior} duty={ship.Duty:f2} hp={Unit.Health} lost={Unit.Down} in={ship.Sorties} out={ship.Returns} runs={ship.Runs} stops={ship.Stops} near={Unit.Closest:f2} hits={Unit.Shots} kills={Unit.Kills} blocked={Unit.Denied} position={Point(ship.State.Feet).ToString("F2")}");
        }

        internal void Render(V eye)
        {
            shown=Unit.Present&&V.DistanceSquared(eye,Unit.Core)<1300*1300;
            model.Tick(Unit.Ship.State,shown);
        }

        internal void Listen(float dt,V ear,Q turn)
        {
            bool active=Unit.Present&&host.Playing&&!host.paused&&host.Campaign.Match.Result==Outcome.Open;
            if(!active){if(audible)Silence();return;}
            audible=true;
            audio.Tick(dt,Unit.Ship.State,true,ear,turn,host.Exposure,.83f);
        }

        internal void Silence()
        {
            audible=false;
            audio?.Clear();
            Array.Clear(history);
        }

        internal Signs Review(V eye,V from,V to)
        {
            if(!shown||!Unit.Present||!host.Playing||host.trip==null||host.trip.Dead)return Signs.None;
            foreach(var item in history)
            {
                if(from!=item.From||to!=item.To||item.Flight!=Unit.Ship.Sorties)continue;
                bool source=V.DistanceSquared(eye,from)>=1.44f;
                var other=item.Victim==0?host.outrider:host.lowWing;
                bool sink=other?.Visible==true&&other.Unit.Key==item.Identity&&other.Unit.Located()&&V.DistanceSquared(eye,to)>.65f;
                return source&&sink?Signs.All:source?Signs.Muzzle:sink?Signs.Hit:Signs.None;
            }
            return Signs.None;
        }

        void Fired(ShellStrike hit)
        {
            var victim=host.armour.Scouts[hit.Index];
            var shot=hit.Shot;
            if(host.Playing&&shown&&victim!=null)
            {
                history[mark++%history.Length]=new(shot.Origin,hit.End,hit.Index,victim.Key,Unit.Ship.Sorties);
                if(audible)audio.Fire(in shot,Signs.Muzzle);
                host.salvoFX?.Fire(FighterWatch.Actor,shot,hit.End,ImpactKind.Metal,Signs.All);
            }
            Record.Event("cannon",$"clock={host.column.Time:f2} weapon={shot.Weapon} victim={hit.Index} loss={hit.Damage} fatal={hit.Destroyed} span={hit.Range:f2} part={hit.Surface}");
        }

        void Hit(int points,Part part)
        {
            if(!Unit.Present){shown=false;model.Clear();Silence();}
            Record.Event("wingHit",$"clock={host.column.Time:f2} received={points} part={part} hp={Unit.Health} down={Unit.Down}");
        }

        public void Dispose()
        {
            Unit?.Clear();
            try{audio?.Dispose();}
            finally
            {
                try{model?.Dispose();}
                finally{if(root)UnityEngine.Object.Destroy(root.gameObject);}
            }
        }
    }
}
