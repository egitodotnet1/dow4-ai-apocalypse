using System;
using Princeps.Sunreach;
using Princeps.Transit;
using UnityEngine;
using static Princeps.Sunreach.Metric;
using V=System.Numerics.Vector3;

namespace Princeps.Ground;

internal sealed partial class Session
{
    Flash salvoFX;

    sealed class Flash : IWitness,IDisposable
    {
        readonly Session host;
        Transform root;
        StrikeFX fx;
        V eye;
        int launches,contacts,denied,peak,frames;
        internal int Visible=>fx?.Cards??0;
        internal Transform Source=>fx!=null?root:null;

        internal Flash(Session owner,int layer)
        {
            host=owner;
            root=Item(null,"Sunreach ordnance");
            root.gameObject.layer=layer;
            try
            {
                fx=new StrikeFX(root,layer,1,KitFile.Open);
                Record.Event("ordnance","atlas ready");
            }
            catch(Exception e){Stop(e);}
        }

        // Path and endpoint require one common, convex sight region. In the
        // contested gun lane a measured hit may also use the two identified hulls.
        bool OverDeck(V p)
        {
            var d=host.titan.City.Route.Root.Position-p;
            return d.X*d.X+d.Z*d.Z<94*94;
        }

        bool OwnView(V a,V b,float radius)
        {
            if(!host.Playing||host.trip==null||host.trip.Dead)return false;
            var at=host.trip.Feet;
            return V.DistanceSquared(at,a)<radius*radius&&V.DistanceSquared(at,b)<radius*radius;
        }

        public Signs Review(int actor,V origin,V end,Signs prior)
        {
            if(host.paused||host.armour==null||host.column==null||host.Campaign.Match.Result!=Outcome.Open)
                return Signs.None;
            if(Math.Abs(actor)>WatchBase)return host.ReviewWatch(actor,eye,origin,end)&prior;
            if(actor==FighterWatch.Actor)return (host.coverWing?.Review(eye,origin,end)??Signs.None)&prior;
            if(actor is -3 or -4)
            {
                var wing=actor==-3?host.outrider:host.lowWing;
                if(wing?.Visible!=true||!wing.Unit.Located())return Signs.None;
                Signs seen=Signs.Muzzle;
                if(host.westTracks?.Visible==true)seen|=Signs.Hit;
                if(V.DistanceSquared(eye,origin)<1.44f)seen&=~Signs.Muzzle;
                if(V.DistanceSquared(eye,end)<.25f)seen&=~Signs.Hit;
                return seen&prior;
            }
            bool air=Math.Abs(actor)==2;
            if(air)
            {
                if(actor<0||!host.Playing||host.trip?.Driving!=true)return Signs.None;
            }
            else
            {
                var tracks=actor>0?host.westTracks:host.eastTracks;
                if(tracks?.Visible!=true)return Signs.None;
                if(actor<0&&!host.WithinWatch(origin)&&!host.armour.Seen(host.column.West))return Signs.None;
            }
            bool duel=Math.Abs(actor)==10&&host.westTracks.Visible&&host.eastTracks.Visible&&
                      host.armour.Seen(host.column.West);
            bool segment=duel||OverDeck(origin)&&OverDeck(end)||OwnView(origin,end,40);
            Signs allowed=segment?Signs.All:Signs.Muzzle;
            if(V.DistanceSquared(eye,origin)<1.2f*1.2f)allowed&=Signs.Hit;
            if(V.DistanceSquared(eye,end)<.5f*.5f)allowed&=Signs.Muzzle;
            return allowed&prior;
        }

        internal void Fire(int actor,Discharge shot,V end,ImpactKind kind,Signs offer)
        {
            if(fx==null)return;
            try
            {
                if(host.Playing)eye=host.sight.Position;
                var approved=Review(actor,shot.Origin,end,offer);
                if(approved==Signs.None||!(actor==FighterWatch.Actor?
                    ThunderVisual.Fire(fx,actor,in shot,end,kind,approved):
                    fx.Fire(actor,in shot,end,kind,actor<0,approved)))
                {denied++;return;}
                launches++;
                if(kind!=ImpactKind.None&&(approved&Signs.Hit)!=0)contacts++;
                if(Math.Abs(actor)<WatchBase)Record.Event("flare",$"actor={actor} kind={kind} proof={approved} weapon={shot.Weapon}");
            }
            catch(Exception e){Stop(e);}
        }

        internal void Salvo(ShellStrike hit)
        {
            bool struck=hit.Damage>0&&hit.Surface!=Part.None;
            bool surface=hit.Range<FireCaps.Standard.For(hit.Shot.Weapon)-.04f;
            var kind=struck?hit.Surface==Part.Track?ImpactKind.Track:ImpactKind.Metal:
                surface?ImpactKind.Earth:ImpactKind.None;
            Fire(struck?10*hit.Actor:hit.Actor,hit.Shot,hit.End,kind,surface?Signs.All:Signs.Muzzle);
        }

        internal void Draw(Camera lens,float dt)
        {
            if(fx==null)return;
            try
            {
                eye=Number(lens.transform.position);
                fx.Tick(dt,eye,Number(lens.transform.rotation),this);
                peak=Math.Max(fx.Cards,peak);
                if(fx.Cards>0)frames++;
            }
            catch(Exception e){Stop(e);}
        }

        internal void Clear()
        {
            if(fx==null)return;
            try{fx.Clear();}
            catch(Exception e){Stop(e);}
        }

        void Stop(Exception e)
        {
            Record.Event("ordnance","detached "+e.GetType().Name+" "+e.Message);
            Dispose();
        }

        public void Dispose()
        {
            var old=fx;fx=null;
            try
            {
                if(old!=null)
                {
                    Record.Event("ordnance",$"starts={launches} hits={contacts} denied={denied} peak={peak} frames={frames} capped={old.Capped}");
                    old.Dispose();
                }
            }
            finally
            {
                if(root)UnityEngine.Object.Destroy(root.gameObject);
                root=null;
            }
        }
    }
}
