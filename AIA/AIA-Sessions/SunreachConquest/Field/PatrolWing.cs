using System;
using Princeps.Sunreach;
using Princeps.Transit;
using UnityEngine;
using static Princeps.Sunreach.Metric;
using V=System.Numerics.Vector3;

namespace Princeps.Ground;

internal sealed partial class Session
{
    PatrolWing outrider,lowWing;
    int LostScouts=>(outrider?.Unit.Down??0)+(lowWing?.Unit.Down??0);

    sealed class PatrolWing : IScoutPost, IDisposable
    {
        readonly Session parent;
        readonly Transform mount;
        readonly RotaryVisual rig;
        readonly MachineAudio sound;
        internal readonly SkyWatch Unit;
        internal bool Visible {get;private set;}
        bool muted;
        PatrolPhase prior;
        float next;
        internal int SeenFrames {get;private set;}
        internal int Renders {get;private set;}
        internal int TotalHits=>Unit.Strikes;

        internal PatrolWing(Session host,int layer,ScoutRoute route=ScoutRoute.Outer)
        {
            parent=host;
            mount=Item(null,route==ScoutRoute.Outer?"Sunreach eastern patrol":"Sunreach inner patrol");
            mount.gameObject.layer=layer;
            mount.gameObject.SetActive(false);
            try
            {
                rig=new RotaryVisual(mount,layer,false,KitFile.Open,1);
                sound=new MachineAudio(host.engines,mount,Machine.Deffkopta);
                using var raw=KitFile.Open("Deffkopta.kit");
                Unit=new SkyWatch(host.armour,this,raw,route){Reaction=Response};
                Pause(true);
                Record.Event("scout",$"ready triangles={rig.Triangles} draws={rig.Draws}");
            }
            catch{Dispose();throw;}
        }

        public bool HomeClear(V p)
        {
            var view=parent.rail?.Public;
            return view!=null&&view.CheckStreet(false)&&view.Street.Lane(p,p,10,8);
        }

        public bool Allow(in Discharge shot,float until)
        {
            var view=parent.rail?.Public;
            return view!=null&&view.CheckStreet(true)&&view.Street.Allows(shot,until,false);
        }

        public RotorMotion Animate(float dt,Deffkopta ship)
        {
            // Keep the blade phase identical for hits and rendering, including
            // movement behind a building. Render() only changes visibility.
            rig.Tick(ship.State,ship.Feedback,0,0,dt);
            Renders++;
            return rig.Motion;
        }

        public void Impact(ShellStrike hit)
        {
            var crew=parent.westTracks;
            if(hit.Destroyed&&hit.Damage>0)
                crew.Fall(hit.End,hit.Shot.Axis,Visible&&Unit.Located()&&hit.Surface!=Part.None);
            if(Visible&&Unit.Located())
            {
                if(!muted)sound.Fire(hit.Shot);
                parent.salvoFX?.Fire(Unit.Actor,hit.Shot,hit.End,ImpactKind.Metal,Signs.All);
            }
            if(crew.Visible)crew.Audio.Hit(Math.Clamp(hit.Damage/185f,.16f,1));
            if(parent.Playing&&parent.trip?.Riding==true)
                parent.display?.UnderFire(parent.trip,hit.Shot.Origin-parent.trip.Feet);
            Record.Event("airStrike",$"clock={parent.column.Time:f2} shot={hit.Shot.Weapon} hit={hit.Surface} damage={hit.Damage} stop={hit.Range:f2} fatal={hit.Destroyed} hp={parent.column.West.Health} seen={Visible}");
        }

        internal void Advance(float dt)
        {
            Unit.Tick(dt,true);
            float now=parent.column.Time;
            var phase=Unit.Patrol?.Phase??PatrolPhase.Parked;
            if(phase==prior&&now<next)return;
            next=now+5;prior=phase;
            Record.Event("sortie",$"clock={now:f2} phase={phase} hp={Unit.Health} position={Point(Unit.Ship.State.Feet).ToString("F2")} takeoffs={Unit.Patrol?.Sorties??0} shots={Unit.Fired} passes={Unit.Patrol?.Passes??0} match={Unit.Seen} denied={Unit.Sheltered} stops={Unit.Blocks} closest={Unit.Nearest:f2} visible={Visible} frames={SeenFrames} poses={Renders} route={Unit.Route}");
        }

        internal void Render(V eye)
        {
            Visible=Unit.Alive&&V.DistanceSquared(eye,Unit.Core)<1300*1300&&Unit.Located();
            if(Visible)SeenFrames++;
            if(mount.gameObject.activeSelf!=Visible)mount.gameObject.SetActive(Visible);
            Pause(false);
        }

        internal void Pause(bool force)
        {
            bool nextMute=force||!Visible||!parent.Playing;
            if(nextMute==muted)return;
            muted=nextMute;
            sound.Pause(muted);
        }

        internal void Sound(V ear,float dt)
        {
            if(muted||!Unit.Alive)return;
            var plane=Unit.Ship;
            var mix=new VehicleSound(ear,Unit.Core,plane.State.Velocity,plane.Feedback,
                plane.State.Landed,!plane.State.Landed,false,false,0,0);
            sound.Tick(dt,in mix);
        }

        internal void Response(int loss,Part part)
        {
            if(loss<=0)return;
            if(!muted)sound.Hit(Math.Clamp(loss/100f,.16f,1));
            if(!Unit.Alive)
            {
                Visible=false;
                Pause(true);
                mount.gameObject.SetActive(false);
            }
            Record.Event("rotorHit",$"time={parent.column.Time:f2} contact={part} loss={loss} left={Unit.Health} down={Unit.Down} route={Unit.Route}");
        }

        public void Dispose()
        {
            if(Unit!=null){Unit.Reaction=null;Unit.Clear();}
            try{sound?.Dispose();}
            finally
            {
                try{rig?.Dispose();}
                finally{if(mount)UnityEngine.Object.Destroy(mount.gameObject);}
            }
        }
    }
}
