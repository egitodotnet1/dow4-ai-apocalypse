using System;
using System.Collections.Generic;
using UnityEngine;
using Princeps.Field;

namespace Princeps.Ground;

// Only these private practice plates accept a hit. No hitbox or health on a game unit is changed.
internal sealed partial class Training
{
    sealed class Mark
    {
        internal GameObject Root;
        internal float Down;
        internal Renderer Face;
        internal Vector3 Position=>Root.transform.position;
        internal Quaternion Heading;
    }

    readonly Objects owned;
    readonly int layer;
    readonly List<Mark> marks=new();
    readonly GameObject root,beam,splash,flash;
    readonly GameObject plates;
    readonly World area;
    GameObject barrier;
    bool live;
    readonly Material brass,iron,white,orange,lit;
    float lastShot=-100;
    internal int Hits {get;private set;}
    internal int Bulls {get;private set;}
    internal float LastHit {get;private set;}=-100;
    internal bool Centre {get;private set;}
    internal int Count=>marks.Count;
    static Color Gold=>new(.83f,.47f,.11f,1);
    GameObject Piece(string name,PrimitiveType type,Material material,Vector3 size,
                     Transform parent,Vector3 offset,Quaternion rotation)
    {
        var obj=owned.Keep(GameObject.CreatePrimitive(type));
        obj.name="Range | "+name;
        obj.layer=layer;
        var collider=obj.GetComponent<Collider>();
        if(collider) collider.enabled=false;
        obj.GetComponent<Renderer>().sharedMaterial=material;
        var part=obj.transform;
        part.SetParent(parent,false); part.localPosition=offset; part.localRotation=rotation; part.localScale=size;
        return obj;
    }

    internal Training(Objects assets,World world,int visibleLayer)
    {
        owned=assets; layer=visibleLayer;area=world;
        root=owned.Make("practice plates",layer);
        root.SetActive(false);
        plates=owned.Make("target rack",layer);
        plates.transform.SetParent(root.transform,false);
        plates.SetActive(false);
        brass=owned.Surface("brass",Gold,.72f,.45f);
        iron=owned.Surface("iron",new Color(.145f,.154f,.17f),.62f,.49f);
        white=owned.Surface("ceramic",new Color(.91f,.87f,.68f),.05f,.33f);
        orange=owned.Surface("signal",new Color(.98f,.11f,.015f),.17f,.44f);
        lit=owned.Surface("tracer",Color.white,.02f,.52f);
        lit.SetColor("_EmissiveColor",new Color(2650,990,130,1));
        orange.SetColor("_EmissiveColor",new Color(72,3,0,1));
        var forward=Quaternion.Euler(0,world.Yaw,0);
        foreach(float angle in new[]{0f,-23f,25f,-50f,58f})
        {
            var side=forward*Quaternion.Euler(0,angle,0)*Vector3.forward;
            float far=angle==0?11f:Math.Abs(angle)>30?12:16;
            for(float d=far;d>=5;d-=1.5f)
            {
                var p=world.Spawn+d*side;
                if(!world.Ground(p.N(),out float height)) continue;
                p.y=height+1.465f;
                var eye=world.Spawn+Vector3.up*1.64f;
                var sight=p-eye;
                if(world.Reach(eye.N(),sight.normalized.N(),sight.magnitude,.01f)<sight.magnitude-.15f) continue;
                var facing=Quaternion.LookRotation(-side,Vector3.up);
                Plate(p,facing);
                break;
            }
        }
        beam=Piece("trace",PrimitiveType.Cube,lit,Vector3.one,root.transform,Vector3.zero,Quaternion.identity);
        splash=Piece("strike",PrimitiveType.Sphere,lit,Vector3.one*.086f,root.transform,Vector3.zero,Quaternion.identity);
        flash=Puppet.Sight(owned,layer,root.transform,Furniture.Flame(),"muzzle bloom");
        PrepareGun();
        beam.SetActive(false); splash.SetActive(false); flash.SetActive(false);
        Record.Event("range","private reactive plates "+marks.Count);
    }

    void Plate(Vector3 p,Quaternion q)
    {
        var go=owned.Make("gong "+(marks.Count+1),layer);
        go.transform.SetParent(plates.transform,false);
        go.transform.SetPositionAndRotation(p,q);
        var mark=new Mark{Root=go,Heading=q};
        var axis=Quaternion.Euler(90,0,0);
        var stand=Piece("mount",PrimitiveType.Cube,iron,new(.076f,1.53f,.072f),plates.transform,
                       p-Vector3.up*.736f-q*Vector3.forward*.085f,q);
        Piece("foot",PrimitiveType.Cube,brass,new(.53f,.095f,.28f),plates.transform,
              p-Vector3.up*1.434f,q);
        Piece("collar",PrimitiveType.Cube,brass,new(.127f,.083f,.126f),plates.transform,
              stand.transform.position-Vector3.up*.08f,q);
        void Ring(float w,Material m,float z)=>
            Piece("disc",PrimitiveType.Cylinder,m,new(w,.014f,w),go.transform,Vector3.forward*z,axis);
        Ring(1.08f,iron,0); Ring(.989f,brass,.019f); Ring(.924f,iron,.033f);
        Ring(.765f,white,.047f); Ring(.701f,iron,.061f); Ring(.501f,white,.075f); Ring(.434f,iron,.089f);
        var face=Piece("bull",PrimitiveType.Cylinder,orange,new(.266f,.014f,.266f),go.transform,Vector3.forward*.105f,axis);
        mark.Face=face.GetComponent<Renderer>();
        marks.Add(mark);
    }

    internal void Enable(bool active)
    {
        if(!active) { RemoveBarrier();ForgetRound(); }
        if(root) root.SetActive(active);
    }

    void RemoveBarrier()
    {
        area.Cover=null;
        if(barrier) barrier.SetActive(false);
    }
    internal bool NearCover(Runner r)
    {
        if(area.Cover is not Barricade b) return false;
        return b.NearFace(r.Foot);
    }
    internal bool PlaceBarrier(Runner r)
    {
        if(!r.Grounded || r.Dodging || r.Climbing || r.Speed.Length()>.9f || !plates.activeInHierarchy) return false;
        var start=r.Foot;
        var dir=System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitZ,r.Facing);
        var center=start+dir*1.94f;
        var side=new System.Numerics.Vector3(dir.Z,0,-dir.X);
        if(!area.Ground(center,out float floor) || Math.Abs(floor-start.Y)>.23f) return false;
        center.Y=floor;
        for(int a=-3;a<=3;a++)
        for(int j=-1;j<=1;j++)
        {
            var p=center+side*(.44f*a)+dir*(.265f*j);
            if(!area.Ground(p,out float height) || Math.Abs(height-floor)>.13f) return false;
        }
        var far=center+dir*1.19f;
        if(!area.Ground(far,out float end) || Math.Abs(end-floor)>.25f ||
           !area.Clearance(center+System.Numerics.Vector3.UnitY*.15f,center+System.Numerics.Vector3.UnitY*.15f,2.73f,.45f)) return false;
        if(!barrier)
        {
            barrier=Puppet.Sight(owned,layer,plates.transform,Furniture.Barrier(),"practice barricade");
        }
        barrier.transform.SetPositionAndRotation(center.U(),r.Facing.U());
        barrier.SetActive(true);
        area.Cover=new Barricade(center,r.Facing);
        Record.Event("practiceCover",$"position={center} heading={r.Heading} height={Barricade.Height} practice=true");
        return true;
    }
    internal void Targets(bool on)
    {
        RemoveBarrier();
        live=on;
        ForgetRound();
        plates.SetActive(on);
        LastHit=lastShot=-100;
        foreach(var m in marks) { m.Down=0; m.Face.sharedMaterial=orange; }
        beam.SetActive(false); splash.SetActive(false); flash.SetActive(false);
    }

    void Punch(Runner player,Shot shot)
    {
        Vector3 start=shot.From.U(),direction=shot.Direction.U(),end=shot.End.U();
        float range=Vector3.Distance(start,end);
        Mark victim=null;
        bool centre=false;
        float nearest=Runner.Range;
        if(live) foreach(var mark in marks)
        {
            if(mark.Down>player.Age)continue;
            var normal=(mark.Heading*Vector3.forward).N();
            if(!player.TestDisc(shot,mark.Position.N(),normal,.54f,ref nearest,out var contact,out float error))continue;
            victim=mark;centre=error<.133f;
            shot=contact;end=shot.End.U();direction=shot.Direction.U();range=Vector3.Distance(start,end);
        }
        if(victim!=null)
        {
            Hits++;
            if(centre) Bulls++;
            Centre=centre; LastHit=player.Age;
            victim.Down=player.Age+1.85f;
            victim.Face.sharedMaterial=lit;
        }
        lastShot=player.Age;
        beam.transform.SetPositionAndRotation((start+end)*.5f,Quaternion.LookRotation(direction,Vector3.up));
        beam.transform.localScale=new(.008f,.008f,range);
        splash.transform.position=end; Discharge(player,shot);
        Record.Event("shot",$"id={shot.Sequence} range={range:0.00}m plate={victim!=null} bull={centre} hits={Hits} from={start}");
    }

    internal void Tick(Runner player)
    {
        if(source!=player) { ForgetRound();source=player; }
        if(player.Release is Shot shot) Punch(player,shot);
        if(live) foreach(var m in marks)
        {
            float left=m.Down-player.Age;
            float u=Mathf.Clamp01(Math.Min(1.85f-left,left)*8);
            m.Root.transform.rotation=m.Heading*Quaternion.Euler(78*u,0,0);
            if(left<=0 && m.Down>0) { m.Face.sharedMaterial=orange; m.Down=0; }
        }
        float age=player.Age-lastShot;
        beam.SetActive(age>=0 && age<.046f && live);
        splash.SetActive(age>=0 && age<.099f && live);
        Spent(player);
    }
}
