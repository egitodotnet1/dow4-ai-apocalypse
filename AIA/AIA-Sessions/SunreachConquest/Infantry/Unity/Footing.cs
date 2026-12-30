using System;
using System.Collections.Generic;
using Princeps.Field;
using UnityEngine;
using Vectrics;
using V=System.Numerics.Vector3;
using Point=System.Numerics.Vector2;

namespace Princeps.Ground;

// Free Walk can stand on a static raised prop even if a ground squad cannot path to the top.
// Nothing here changes unit navigation, physics, camera culling, fog or collision layers.
internal sealed partial class World
{
    internal sealed class OnFoot:IField,ITraverse,IObstacle
    {
        readonly World map;
        readonly WalkBoundary limit;
        readonly HashSet<int> announced=new();
        internal OnFoot(World world)
        {
            map=world;
            try
            {
                var loop=map.nav.GetPlayableArea();
                if(loop==null || loop.Length<3 || loop.Length>4096) return;
                var vertices=new Point[loop.Length];
                for(int i=0;i<loop.Length;i++)
                {
                    var v=Vector2DUtil.ToVector3(loop[i],0);
                    vertices[i]=new(v.x,v.z);
                }
                var shape=new WalkBoundary(vertices,new(map.Home.x,map.Home.z));
                if(shape.Valid && shape.Contains(new(map.Spawn.x,map.Spawn.z),.15f)) limit=shape;
                Record.Event("boundary",$"foot loop points={loop.Length} valid={limit!=null}");
            }
            catch(Exception e) { Record.Event("boundary","using stock pathing "+e.GetType().Name); }
        }

        public float Reach(V origin,V direction,float max,float radius)=>
            map.Reach(origin,direction,max,radius);
        public bool Clearance(V start,V end,float height,float radius)=>
            map.Clearance(start,end,height,radius);
        public bool Top(V at,float height,out float y)=>map.Top(at,height,out y);
        public bool Sweep(V from,V to,float body,float width)=>map.Sweep(from,to,body,width);
        public bool Headroom(V from,float before,float after,float width)=>map.Headroom(from,before,after,width);
        public bool Ground(V p,out float floor)
        {
            bool ordinary=map.Ground(p,out floor);
            if(limit==null || map.Cover is Barricade block && block.Inside(p)) return ordinary;
            if(!limit.Contains(new Point(p.X,p.Z),.14f)) return false;
            float terrain=ordinary?floor:Height(p.X,p.Z);
            if(!float.IsFinite(terrain)) return false;
            if(!FindFloor(p,terrain,ordinary,out var hit)) return ordinary;
            float at=hit.point.y;
            if(at-terrain<.12f && ordinary) return true;
            // A single spike, post, vertical face or narrow prop cannot carry both boots.
            var probe=new V(p.X,at,p.Z);
            for(int k=0;k<4;k++)
            {
                V delta=k<2?V.UnitX:V.UnitZ;
                if(!FindFloor(probe+delta*((k%2==0?1:-1)*.145f),terrain,ordinary,out var foot,.235f) ||
                   Math.Abs(foot.point.y-at)>.166f) return ordinary;
            }
            if(Record.Inspect && announced.Count<24 && announced.Add(hit.collider.GetInstanceID()))
            {
                Record.Event("footing",$"candidate={p} y={at:0.000} ground={terrain:0.000} layer={LayerMask.LayerToName(hit.collider.gameObject.layer)} name={hit.collider.name} routed={ordinary}");
            }
            floor=at;
            return true;
        }

        bool FindFloor(V from,float terrain,bool routed,out RaycastHit hit,float above=1.46f)
        {
            Vector3 start=from.U()+Vector3.up*(above+.034f);
            float distance=above+Math.Clamp(from.Y-terrain+.124f,.15f,3.24f);
            if(!Physics.Raycast(start,Vector3.down,out hit,distance,-5,QueryTriggerInteraction.Ignore)) return false;
            if(!hit.collider || hit.normal.y<.69f || hit.point.y-terrain<.119f ||
               hit.collider.attachedRigidbody || map.CameraEffect(hit.collider)) return false;
            var obj=hit.collider.gameObject;
            var name=LayerMask.LayerToName(obj.layer)??"";
            if(name.Contains("Unit") || name.Contains("Vehicle") || name.Contains("Puppet") ||
               name.Contains("Camera") || name.Contains("Water") || name.Contains("Culling") ||
               hit.collider.GetComponentInParent<Animator>()) return false;
            return WalkBoundary.Support(terrain,hit.point.y,from.Y,hit.normal.y,routed,hit.collider.TryCast<TerrainCollider>()!=null);
        }
    }
}
