using System;
using System.Numerics;
using Princeps.Transit;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Sunreach;

// A track is a reference to a single sortie. Its pose, health and weapon
// eligibility are read afresh, including for a round already in flight.
internal sealed partial class AirDefence
{
    internal sealed class Track
    {
        internal readonly int Id,Side;
        internal readonly MachineHull Hull;
        internal readonly Ferry Shuttle;
        internal readonly SkyWatch Scout;
        internal readonly FighterWatch Fighter;
        internal bool Combatant=>Scout!=null||Fighter!=null;
        internal int Loss,Hits;
        internal readonly Vector3 Point;
        internal Track(int index,MachineHull skin,int side,Ferry ferry)
        {
            Id=index;Side=side;Hull=skin;Shuttle=ferry;
            Point=side==1?new(0,3.74f,5.01f):new(0,2.44f,6.76f);
        }
        internal Track(int index,SkyWatch wing)
        {
            Id=index;Side=-1;Hull=wing.Body;Scout=wing;
            Point=new(0,1.70f,1.12f);
        }
        internal Track(FighterWatch patrol)
        {
            Id=4;Side=1;Fighter=patrol;Point=ThunderHull.Heart;
        }
        internal float Surface(Vector3 p,Vector3 d,float limit,float radius,out Part hit)=>
            Fighter!=null?Fighter.Body.Reach(p,d,limit,radius,true,out hit):Hull.Reach(p,d,limit,radius,true,out hit);
        internal Aircraft Pose=>Fighter?.Ship.State??Scout?.Ship.State??Shuttle.Air;
        internal Vector3 Centre=>Pose.Feet+Transform(Point,Pose.Rotation);
        internal long Key=>Fighter?.Key??Scout?.Key??(long)(Shuttle.Returns+1)*8+Id+1;
        internal bool Present=>Fighter?.Present??Scout?.Alive??true;
        internal bool Vulnerable=>Present&&!Pose.Landed&&(Combatant||Shuttle.Armour>0)&&
            (Fighter!=null||DistanceSquared(Pose.Feet,(Scout?.Apron??Shuttle.Home).Feet)>75*75);
        internal AirMark Read()=>new(Key,Side,Centre,Pose.Velocity,true);
        internal int Wound(int amount,Part part)
        {
            int loss=Fighter!=null?Fighter.Hit(amount,part):Scout!=null?Scout.Hit(amount,part):Shuttle.Hit(amount);
            if(loss>0){Loss+=loss;Hits++;}
            return loss;
        }
    }
    readonly Encounters field;
    readonly Front front;
    readonly Boarders board;
    readonly Acolyte keeper;
    internal readonly Track[] Planes=new Track[5];
    internal delegate bool SafeFire(int side,in Discharge ray,float length);
    internal SafeFire ClearStreet {get;set;}
    internal int SightLines,Covered,Screened;
    const float Calibre=.009f;

    internal AirDefence(Encounters field,Acolyte priest)
    {
        this.field=field;keeper=priest;
        front=field.Group.Battle;
        board=front.Infantry;
        Planes[0]=new(0,field.Shuttle,1,front.West.Ship);
        Planes[1]=new(1,field.Lifter,-1,front.East.Ship);
        for(int i=0;i<field.Scouts.Length;i++)
            if(field.Scouts[i]!=null)Planes[2+i]=new(2+i,field.Scouts[i]);
        if(field.Fighter!=null)Planes[4]=new(field.Fighter);
        for(int k=0;k<gunners.Length;k++)gunners[k]=new();
    }

    Track Match(long key)
    {
        if(key!=0)foreach(var track in Planes)if(track?.Present==true&&track.Key==key)return track;
        return null;
    }

    // All geometry is evaluated at the current deck transform. A friendly in
    // front of a door, a priest or another vehicle can break the lane.
    bool Clear(Marine man,Track except,Vector3 p,Vector3 ray,float distance,bool full,int originalSide=0)
    {
        if(!(distance>.0001f&&distance<=AirGuard.Range+.001f))return false;
        var deck=front.City.Frame;
        var at=deck.Recover(p);
        var dir=Transform(ray,Quaternion.Conjugate(deck.Turn));
        float d=front.City.Hull.Trace(at,dir,distance,Calibre);
        if(d<distance-.001f)return false;
        if(keeper!=null&&keeper.Reach(at,dir,d,.032f)<d-.001f)return false;
        if(board.Ray(man,at,dir,ref d)!=null)return false;
        if(field.Foot is {Dead:false,Inside:false,Riding:false} foot&&!foot.Rider.OnDeck)
        {
            var r=new Vector3(.33f,0,.33f);
            if(Cabin.Box(p,ray,foot.Feet-r,foot.Feet+r+UnitY*foot.Man.Height,Calibre,d)<d)return false;
        }
        // Direct line to an exposed fuselage. The shot sweep below also
        // checks the predicted path and world terrain before spending ammo.
        var land=field.Group.Terrain;
        if(land.Walls.Trace(p,ray,d,Calibre)<d-.001f||land.Earth.Trace(p,ray,d,Calibre)<d-.001f)return false;
        if(field.Imperial.Reach(p,ray,d,Calibre,true,out _)<d||
           field.Green.Reach(p,ray,d,Calibre,true,out _)<d)return false;
        foreach(var plane in Planes)
        {
            if(plane==except||plane?.Present!=true)continue;
            if(plane.Surface(p,ray,d,Calibre,out _)<d)return false;
        }
        if(!full)return true;
        if(ClearStreet==null)return false;
        var shot=new Discharge(0,0,p,ray,1,0);
        return field.ClearDrops(in shot,d)&&ClearStreet(man?.Side??originalSide,in shot,d);
    }

    bool See(Marine m,Track track)
    {
        if(track==null||track.Side!=-m.Side||!track.Vulnerable)return false;
        var p=front.City.Frame.Project(m.Sight);
        var to=track.Centre-p;
        float span=to.Length();
        if(!(span>.2f&&span<=AirGuard.Range))return false;
        var ray=to/span;
        SightLines++;
        float d=track.Surface(p,ray,span,Calibre,out var hit);
        if(hit!=Part.None&&d>.2f&&Clear(m,track,p,ray,d,false))return true;
        Covered++;
        return false;
    }
}
