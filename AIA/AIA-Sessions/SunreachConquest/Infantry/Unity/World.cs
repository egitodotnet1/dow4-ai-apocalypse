using System;
using KingArt.BattleLib;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.Navigation;
using KingArt.GameLib;
using UnityEngine;
using Vectrics;
using Princeps.Field;
using V=System.Numerics.Vector3;

namespace Princeps.Ground;

// Walk on this skirmish's actual navigation surface. No fog, ownership, teleport or unit commands.
internal sealed partial class World:IField,ITraverse,IObstacle,ISeatRay
{
    readonly NavigationSystem nav;
    readonly Battle battle;
    readonly BattleSlotId slot;
    readonly int homeId;
    internal int Headquarters=>homeId;
    internal readonly Vector3 Home;
    internal readonly Vector3 Spawn;
    internal readonly float Yaw;
    readonly Rect bounds;
    internal Barricade? Cover;
    internal Survey NewSurvey()=>new Survey(new V(bounds.xMin,0,bounds.yMin),bounds.width,bounds.height,2.25f);
    static Vector2D Plane(float x,float z)=>Vector2DUtil.ToVector2D(new Vector3(x,0,z));
    internal static float Height(float x,float z)=>Assets.Code.BattleUtil.BattlefieldUtilExtension.GetFloorHeight(Plane(x,z));

    static bool HQ(Battle owner,BattleSlotId player,out int entity,out Vector3 location)
    {
        location=Vector3.zero; entity=-1;
        var structures=owner._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>();
        if(structures==null) return false;
        var ids=new Il2CppSystem.Collections.Generic.List<int>();
        structures.GetHqEntitiesOfBattleSlot(player,ids);
        if(ids.Count==0 || !structures._entityIdToStructureId.TryGetValue(ids[0],out var id)) return false;
        entity=ids[0];
        location=Vector2DUtil.ToVector3(structures.GetStructurePosition(id),0);
        location.y=Height(location.x,location.z);
        return true;
    }

    internal World(Game game,Camera camera)
    {
        battle=Battle.Instance??throw new InvalidOperationException("Waiting for battlefield");
        nav=battle._navigationSystem??throw new InvalidOperationException("Waiting for navigation");
        slot=game.LocalPlayerBattleSlotId;
        if(!HQ(battle,slot,out homeId,out Home)) throw new InvalidOperationException("Waiting for local headquarters");
        bounds=Perimeter(battle,Home);
        var facing=camera.transform.forward; facing.y=0; facing.Normalize();
        if(facing.sqrMagnitude<.9f) facing=Vector3.forward;
        float best=-1e6f;
        for(int k=0;k<32;k++)
        {
            var dir=Quaternion.Euler(0f,11.25f*k,0f)*facing;
            for(int n=0;n<3;n++)
            {
                Vector3 spot=Home+dir*(9+n*3);
                if(!Ground(spot.N(),out float ground) || Math.Abs(ground-Home.y)>4f) continue;
                spot.y=ground;
                float value=Vector3.Dot(dir,facing)*4-.15f*n;
                for(int i=1;i<=8;i++)
                {
                    var q=spot+dir*(i*1.95f);
                    if(!Ground(q.N(),out float y) || Math.Abs(y-ground)>1.65f) break;
                    value+=1;
                }
                if(value<=best) continue;
                best=value; Spawn=spot;
                Yaw=MathF.Atan2(dir.x,dir.z)*Mathf.Rad2Deg;
            }
        }
        if(best<-100) throw new InvalidOperationException("No legal player start near HQ");
        Record.Event("spawn",$"slot={(int)slot} hq={homeId} base={Home} location={Spawn} heading={Yaw:0.0} score={best:0.0} map={bounds}");
    }

    internal bool Owned(Game game)
    {
        return game.LocalPlayerBattleSlotId.Equals(slot) && Battle.Instance?.Pointer==battle.Pointer &&
               HQ(battle,slot,out int id,out var p) && id==homeId && (Home-p).sqrMagnitude<1;
    }
    static Rect Perimeter(Battle owner,Vector3 basePoint)
    {
        var config=owner._battlefieldConfig;
        if(config==null) throw new InvalidOperationException("Waiting for battlefield perimeter");
        bool Plausible(Rect area)=>float.IsFinite(area.xMin+area.yMin+area.xMax+area.yMax) &&
            area.width>9 && area.height>9 && area.xMin<basePoint.x && area.xMax>basePoint.x &&
            area.yMin<basePoint.z && area.yMax>basePoint.z;
        Rect Outline(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector2D> pts)
        {
            if(pts==null || pts.Length<3) return default;
            var first=Vector2DUtil.ToVector3(pts[0],0);
            var min=first;var max=first;
            for(int i=1;i<pts.Length;i++)
            {
                var p=Vector2DUtil.ToVector3(pts[i],0);
                min=Vector3.Min(min,p);max=Vector3.Max(max,p);
            }
            return new Rect(min.x,min.z,max.x-min.x,max.z-min.z);
        }
        try
        {
            var area=Outline(owner._navigationSystem.GetPlayableArea());
            if(Plausible(area)) { Record.Event("map","navigation play area");return area; }
        }
        catch(Exception ex) { Record.Event("map","navigation area unavailable "+ex.GetType().Name); }
        var scenario=Outline(config.PlayableArea);
        if(Plausible(scenario)) { Record.Event("map","scenario play area");return scenario; }
        try
        {
            var a=KingArt.DOW.Utils.ScenarioUtil.GetPerimeterRect(config);
            if(Plausible(a)) return a;
        }
        catch(Exception ex) { Record.Event("map","using world border "+ex.GetType().Name); }
        var border=Outline(config.WorldBorder);
        if(!Plausible(border)) throw new InvalidOperationException("Waiting for world border");
        return border;
    }
    bool Inside(float x,float z)=>x>bounds.xMin && x<bounds.xMax && z>bounds.yMin && z<bounds.yMax;
    bool Legal(float x,float z)=>Inside(x,z) && nav.IsLegalPosition(Plane(x,z),NavMeshType.Ground);
    public bool Ground(V p,out float height)
    {
        height=0;
        bool onCover=Cover.HasValue && Cover.Value.Inside(p);
        if(onCover && !Cover.Value.Surface(p,out height)) return false;
        float x=p.X,z=p.Z;
        const float r=.145f;
        if(!Legal(x,z)||!Legal(x-r,z)||!Legal(x+r,z)||!Legal(x,z-r)||!Legal(x,z+r)) return false;
        if(!onCover) height=Height(x,z);
        return float.IsFinite(height);
    }

    internal string LastBlock {get;private set;}="";
    bool Deny(string kind)
    {
        if(Record.Inspect) LastBlock=kind;
        return false;
    }
    bool volumeLogged;
    bool CameraEffect(UnityEngine.Collider item)
    {
        // Level-wide focus volumes have solid box colliders so HDRP can measure camera distance.
        // Exclude only those components. Bodies, props, buildings and real ceilings still block the path.
        if(!item || item.attachedRigidbody || !item.gameObject) return false;
        var obj=item.gameObject;
        if(obj.layer!=30) return false;
        bool effect=obj.name=="DOF_zoomin_volume" || obj.GetComponent<UnityEngine.Rendering.Volume>();
        if(effect && Record.Inspect && !volumeLogged)
        {
            volumeLogged=true;
            Record.Event("focusVolume",$"name={obj.name} layer={LayerMask.LayerToName(obj.layer)} size={item.bounds.size}");
        }
        return effect;
    }
    // Read-only test of a known camera volume. It cannot move the player or modify a collider.
    void ProbeFocus(UnityEngine.Collider item)
    {
        string previous=LastBlock;
        bool prior=sweptFocus;
        try
        {
            var bounds=item.bounds;
            Vector3 bottom=bounds.center+Vector3.up*(bounds.extents.y+.33f);
            Vector3 top=bottom+Vector3.up;
            const float radius=.149f,distance=.29f;
            bool first=Physics.CapsuleCast(bottom,top,radius,Vector3.down,out var h,
                 distance,-5,QueryTriggerInteraction.Ignore) && h.collider==item;
            bool pass=first && ThroughVolume(bottom,top,radius,Vector3.down,distance,true);
            Record.Event("probeFocus",$"item={item.name} first={first} clear={pass} stopped={(first && !pass?LastBlock:"-")}");
        }
        catch(Exception error) { Record.Event("probeFocus","skipped "+error.GetType().Name); }
        finally {LastBlock=previous;sweptFocus=prior;}
    }
    // CapsuleCastAll is absent in this player. Never drop the layer from the query.
    // An exact second sweep tests all other layers. On the focus layer itself a chain
    // of slightly expanded overlapping spheres conservatively covers the entire capsule.
    bool ThroughVolume(Vector3 low,Vector3 high,float radius,Vector3 direction,float distance,bool probe=false)
    {
        const int focus=1<<30;
        if(Physics.CapsuleCast(low,high,radius,direction,out _,distance,-5&~focus,QueryTriggerInteraction.Ignore))
            return Deny("solid after focus");
        var tube=FollowVolume.Cover((high-low).magnitude,radius);
        for(int j=0;j<=tube.Pieces;j++)
        {
            Vector3 start=Vector3.Lerp(low,high,j/(float)tube.Pieces);
            foreach(var contact in Physics.SphereCastAll(start,tube.Radius,direction,distance,focus,QueryTriggerInteraction.Ignore))
                if(!CameraEffect(contact.collider)) return Deny("solid shares focus layer");
        }
        if(!sweptFocus && Record.Inspect)
        {
            sweptFocus=true;
            Record.Event(probe?"probeTube":"focusSweep",$"spheres={tube.Pieces+1} radius={tube.Radius:0.000} gap={distance:0.000}");
        }
        return true;
    }
    bool sweptFocus;

    public bool Clearance(V from,V to,float height,float radius)
    {
        if(Cover is Barricade block && !block.Clear(from,to,height,radius)) return Deny("practice-solid");
        Vector3 delta=(to-from).U();
        // Leave the same floor tolerance for the end spheres as the eight ground samples below.
        // Keep a full-height capsule at the head and never exclude buildings or units from clearance.
        Vector3 low=Vector3.up*(radius+.085f),high=Vector3.up*(height-radius);
        var end=to.U();
        if(Physics.CheckCapsule(end+low,end+high,radius,-5,QueryTriggerInteraction.Ignore))
        {
            var overlaps=Physics.OverlapCapsule(end+low,end+high,radius,-5,QueryTriggerInteraction.Ignore);
            if(overlaps.Length==0) return Deny("uncertain overlap");
            foreach(var obj in overlaps)
            {
                if(CameraEffect(obj)) continue;
                return Deny(Record.Inspect && obj?"overlap-"+obj.gameObject.name+" layer="+obj.gameObject.layer:"overlap");
            }
        }
        float distance=delta.magnitude;
        if(distance<.001f) return true;
        if(Physics.CapsuleCast(from.U()+low,from.U()+high,radius,delta/distance,out RaycastHit hit,
                               distance,-5,QueryTriggerInteraction.Ignore))
        {
            if(!CameraEffect(hit.collider))
                return Deny(Record.Inspect && hit.collider?"cast-"+hit.collider.gameObject.name+" layer="+hit.collider.gameObject.layer:"cast");
            if(!ThroughVolume(from.U()+low,from.U()+high,radius,delta/distance,distance)) return false;
        }
        for(int j=0;j<=8;j++)
        {
            var spot=from.U()+delta*(j/8f);
            if(!Inside(spot.x,spot.z) || Height(spot.x,spot.z)>spot.y+.085f) return Deny("terrain");
        }
        return true;
    }

    public bool Top(V at,float limit,out float height)
    {
        height=0;
        if(!Inside(at.X,at.Z)) return false;
        if(Cover is Barricade block && block.Inside(at) && block.Lip<=at.Y+limit)
        {
            height=block.Lip;
            return true;
        }
        Vector3 p=at.U();
        float origin=at.Y+limit+.06f;
        p.y=origin;
        if(!Physics.Raycast(p,Vector3.down,out RaycastHit contact,limit+.18f,-5,QueryTriggerInteraction.Ignore))
            return false;
        if(!contact.collider || CameraEffect(contact.collider) || contact.collider.attachedRigidbody || contact.normal.y<.63f ||
           contact.collider.GetComponentInParent<Animator>()) return false;
        var name=LayerMask.LayerToName(contact.collider.gameObject.layer);
        if(name!=null && (name.Contains("Unit") || name.Contains("Vehicle") || name.Contains("Puppet"))) return false;
        height=contact.point.y;
        return float.IsFinite(height);
    }

    public bool Sweep(V from,V to,float body,float width)
    {
        if(Cover is Barricade block && !block.Clear(from,to,body,width)) return false;
        var shift=(to-from).U();
        float length=shift.magnitude;
        if(length<1e-5f) return true;
        float radius=Math.Min(width,body*.42f);
        var lower=from.U()+Vector3.up*(radius+.01f);
        var upper=from.U()+Vector3.up*(body-radius);
        var ray=shift/length;
        if(!Physics.CapsuleCast(lower,upper,radius,ray,out var hit,length,-5,QueryTriggerInteraction.Ignore)) return true;
        if(!CameraEffect(hit.collider)) return Deny("motion obstacle");
        return ThroughVolume(lower,upper,radius,ray,length);
    }

    public bool Headroom(V feet,float before,float after,float radius)
    {
        var p=feet.U()+Vector3.up*(before-radius);
        float distance=after-before+.014f;
        if(!Physics.SphereCast(p,radius,Vector3.up,out var hit,distance,-5,QueryTriggerInteraction.Ignore)) return true;
        if(!CameraEffect(hit.collider)) return false;
        foreach(var more in Physics.SphereCastAll(p,radius,Vector3.up,distance,-5,QueryTriggerInteraction.Ignore))
            if(!CameraEffect(more.collider)) return false;
        return true;
    }

    internal bool ClearShot(V origin,V direction,float distance,Transform source,Transform target,out string stop)
    {
        stop=null;
        if(!float.IsFinite(origin.LengthSquared()+direction.LengthSquared()+distance) || distance<.001f ||
           Math.Abs(direction.LengthSquared()-1)>.001f) {stop="bad ray"; return false;}
        var from=origin.U();
        var dir=direction.U();
        // Only ignore confirmed child colliders of the firing member and the member we actually hit.
        // Other friendly troops, other tanks and world geometry remain solid.
        if(Physics.Raycast(from,dir,out RaycastHit first,distance,-5,QueryTriggerInteraction.Ignore))
        {
            bool BoundTo(Transform t,Transform root)=>t && root && (t==root || t.IsChildOf(root));
            bool Own(Transform t)=>BoundTo(t,source) || BoundTo(t,target);
            string Reason(RaycastHit hit)=>hit.collider?$"collider {hit.collider.gameObject.name} layer={hit.collider.gameObject.layer} distance={hit.distance:0.00}":"unknown collider";
            if(!Own(first.transform) && !CameraEffect(first.collider)) { stop=Reason(first);return false; }
            foreach(var hit in Physics.RaycastAll(from,dir,distance,-5,QueryTriggerInteraction.Ignore))
            {
                if(Own(hit.transform) || CameraEffect(hit.collider)) continue;
                stop=Reason(hit);return false;
            }
        }
        for(float t=Math.Min(.4f,distance);;t=Math.Min(distance,t+.4f))
        {
            var p=from+dir*t;
            if(!Inside(p.x,p.z)) {stop="map edge";return false;}
            if(p.y<Height(p.x,p.z)) {stop="terrain";return false;}
            if(t>=distance) return true;
        }
    }
    public float Reach(V origin,V direction,float max,float radius)=>Trace(origin,direction,max,radius,null);
    public float ReachSeat(V eye,V direction,float distance,int vehicle,int member)=>
        Trace(eye,direction,distance,.095f,Control.Part(vehicle,member,true));
    float Trace(V origin,V direction,float max,float radius,Transform self)
    {
        if(max<.001f) return Math.Max(0,max);
        if(Cover is Barricade block) max=block.Ray(origin,direction,max,radius);
        if(max<.001f) return Math.Max(0,max);
        var from=origin.U();
        var dir=direction.U();
        RaycastHit hit;
        if(radius>0 ? Physics.SphereCast(from,radius,dir,out hit,max,-5,QueryTriggerInteraction.Ignore)
                    : Physics.Raycast(from,dir,out hit,max,-5,QueryTriggerInteraction.Ignore))
        {
            bool Own(Transform t)=>self && t && (t==self || t.IsChildOf(self));
            if(!Own(hit.transform) && !CameraEffect(hit.collider)) max=Math.Min(max,hit.distance);
            else
            {
                var set=radius>0 ? Physics.SphereCastAll(from,radius,dir,max,-5,QueryTriggerInteraction.Ignore) :
                    Physics.RaycastAll(from,dir,max,-5,QueryTriggerInteraction.Ignore);
                foreach(var obstacle in set)
                    if(!Own(obstacle.transform) && !CameraEffect(obstacle.collider)) max=Math.Min(max,obstacle.distance);
            }
        }
        // Some battlefields use collision height fields without a PhysX terrain collider.
        float limit=max;
        float step=radius>0?.19f:.6f;
        for(float t=Math.Min(limit,step);t<=limit && t>0;t=Math.Min(t+step,limit))
        {
            var p=from+dir*t;
            if(!Inside(p.x,p.z)) return t;
            if(t>40) step=Math.Min(3f,t*.0175f);
            if(p.y<Height(p.x,p.z)+radius) return Math.Max(0,t-step*.41f);
            if(radius>.12f && !Legal(p.x,p.z)) return Math.Max(0,t-step);
            if(t>=limit) break;
        }
        return max;
    }
}
