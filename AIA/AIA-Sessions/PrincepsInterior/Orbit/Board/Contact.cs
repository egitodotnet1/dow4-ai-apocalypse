using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

internal sealed partial class Boarders
{
    const float GunRange=43;
    internal int Hits, Kills;
    internal int WestFire, EastFire;
    bool ClearSight(Marine m,Marine to)
    {
        Vector3 delta=to.Chest-m.Sight;
        float distance=delta.Length();
        if(distance<.02f||distance>GunRange)return false;
        return Shell.Trace(m.Sight,delta/distance,distance,0)>=distance-.01f;
    }

    int LookFor(Marine m)
    {
        int best=-1;
        float price=float.MaxValue;
        foreach(var to in Roster)
        {
            if(!to.OnBoard||to.Side==m.Side)continue;
            float d2=DistanceSquared(to.Chest,m.Sight);
            if(d2>GunRange*GunRange)continue;
            float priority=d2*(m.Focus==to.Slot?.55f:1f);
            if(m.LastSource==to.Slot&&Time-m.LastHit<3)priority*=.65f;
            if(priority>=price||!ClearSight(m,to))continue;
            best=to.Slot;
            price=priority;
        }
        return best;
    }

    // Ray versus upright capsule. Entry is compared with both end caps and the
    // finite cylinder. A friendly can shield an enemy, even above or below us.
    internal static float Intersect(Marine body,Vector3 start,Vector3 dir,float limit)
        => Capsule(body,start-body.Feet,dir,limit);

    internal static float Capsule(Marine body,Vector3 origin,Vector3 dir,float limit)
    {
        float r=body.Radius;
        float end=body.Height-r;
        float a=dir.X*dir.X+dir.Z*dir.Z;
        float b=origin.X*dir.X+origin.Z*dir.Z;
        float c=origin.X*origin.X+origin.Z*origin.Z-r*r;
        float h=b*b-a*c;
        if(c<=0&&origin.Y>=r&&origin.Y<=end)return 0;
        if(h>=0&&a>1e-9f)
        {
            float t=(-b-Sqrt(h))/a;
            float y=origin.Y+t*dir.Y;
            if(t>=0&&t<limit&&y>=r&&y<=end)limit=t;
        }
        for(int i=0;i<2;i++)
        {
            Vector3 offset=origin-UnitY*(i==0?r:end);
            float s=Dot(offset,dir);
            float q=offset.LengthSquared()-r*r;
            if(q<=0)return 0;
            float disc=s*s-q;
            if(disc<0)continue;
            float t=-s-Sqrt(disc);
            if(t>=0&&t<limit)limit=t;
        }
        return limit;
    }

    internal Marine Ray(Marine shooter,Vector3 start,Vector3 dir,ref float reach)
    {
        Marine near=null;
        foreach(var m in Roster)
        {
            if(m==shooter||!m.OnBoard)continue;
            float direct=Intersect(m,start,dir,reach);
            if(direct>=reach)continue;
            near=m;reach=direct;
        }
        return near;
    }

    internal bool FirePlayer(Vector3 start,Vector3 direction,ref float range,int points,out Impact impact)
    {
        impact=default;
        if(!Owner.OnBoard||Match.Result!=Outcome.Open||range<=0||points<=0||!float.IsFinite(range)||
           !(direction.LengthSquared()>.00001f))return false;
        var ray=Normalize(direction);
        float length=range;
        var contact=Ray(Owner,start,ray,ref length);
        if(contact==null||Shell.Trace(start,ray,length,0)<length-.005f)return false;
        range=length;
        if(contact.Side==Owner.Side)
        {
            FriendlyStops++;
            impact=new(Owner.Slot,contact.Slot,0,start,start+range*ray,false);
            return true;
        }
        int dealt=Math.Min(contact.Health,points);
        impact=Take(Owner,contact,dealt,start,start+length*ray);
        return true;
    }

    internal Impact Take(Marine source,Marine victim,int points,Vector3 at,Vector3 end)
    {
        int injury=Math.Clamp(points,0,victim.Health);
        if(injury==0||Match.Result!=Outcome.Open||victim.Side==source.Side)return default;
        victim.Health-=injury;
        victim.LastHit=Time;
        victim.LastSource=source.Slot;
        HitCount++;
        if(!victim.Alive)
        {
            Relieve(victim);
            victim.Ready=Time+Match.Reinforce(victim.Side);
            victim.Downs++;
            Match.Loss(victim.Side);
            source.Frags++;
            Kills++;
        }
        var hit=new Impact(source.Slot,victim.Slot,injury,at,end,!victim.Alive);
        Report?.Invoke(hit);
        return hit;
    }

    // Both roles spend the same rounds and inherit the same burst and reload.
    internal void Spend(Marine m,Vector3 endpoint)
    {
        m.FireTo=endpoint;
        m.Shots++;m.Reserve--;
        if(m.Side>0)WestFire++;else EastFire++;
        m.Flash=.091f;
        if(m.Reserve==0)m.Reload=m.Side>0?2.14f:2.42f;
        m.Cool=m.Side>0?.19f:.16f;
        if(m.Shots%3==0)m.Cool+=.46f+Draw()*.21f;
    }

    void Burst(Marine m,Marine to)
    {
        Vector3 start=m.Sight;
        float distance=Distance(start,to.Chest);
        if(distance<.05f||distance>GunRange||!ClearSight(m,to))
        {
            m.Focus=-1;m.Scan=0;
            HardStops++;
            return;
        }
        // Check the intended ray before applying dispersion, then reject any
        // final path through a friendly before spending a round.
        Vector3 aim=Normalize(to.Chest-start);
        float check=distance;
        var line=Ray(m,start,aim,ref check);
        if(line!=null&&line.Side==m.Side)
        {
            FriendlyStops++;
            m.Cool=.17f;
            return;
        }
        // Aim within the visible silhouette. The larger Ork rig shouldn't
        // be a free centre-mass hit while an equally exposed Cadian gets
        // a smaller target and a second independent accuracy advantage.
        var lateral=to.Advance-aim*Dot(to.Advance,aim);
        float drift=Min(.10f,.023f*to.Move*lateral.Length());
        float width=Math.Clamp(to.Radius/.38f,.85f,1.16f);
        float spread=(.225f+.0225f*distance)*width+.037f*m.Move+drift;
        float angle=Draw()*(2*PI);
        float radius=Sqrt(Draw())*spread;
        Vector3 across=Cross(aim,UnitY);
        if(across.LengthSquared()<1e-5f)across=UnitX;
        else across=Normalize(across);
        Vector3 axis=Normalize(to.Chest-start+radius*(Cos(angle)*across+Sin(angle)*UnitY));
        float reach=Shell.Trace(start,axis,GunRange,0);
        var hit=Ray(m,start,axis,ref reach);
        if(hit!=null&&hit.Side==m.Side)
        {
            FriendlyStops++;m.Cool=.17f;
            return;
        }
        Spend(m,start+axis*reach);
        if(hit==null){Missed++;return;}
        Hits++;
        int damage=m.Side>0?23:18;
        if(hit.Player)damage=14;
        int j=hit.Slot;
        if(pending[j]<hit.Health)
        {
            killer[j]=m.Slot;
            wound[j]=m.FireTo;
        }
        pending[j]+=damage;
    }

    void Fight()
    {
        Array.Clear(pending,0,pending.Length);
        foreach(var m in Roster)
        {
            if(m.Player||!m.OnBoard)continue;
            m.Cool-=Step;m.Scan-=Step;m.Flash=Max(0,m.Flash-Step);
            if(m.Reload>0)
            {
                m.Reload=Max(0,m.Reload-Step);
                if(m.Reload==0){m.Reserve=m.Magazine;m.Clips++;}
            }
            if(m.Scan<=0||m.Focus>=0&&!Roster[m.Focus].OnBoard)
            {
                int pick=LookFor(m);
                if(m.Focus!=pick)m.Aim=.24f+Draw()*.18f;
                m.Focus=pick;
                m.Scan=.18f+Draw()*.15f;
            }
            if(m.Focus<0||m.Reload>0)continue;
            m.Aim-=Step;
            if(m.Cool>0||m.Aim>0)continue;
            var enemy=Roster[m.Focus];
            var delta=enemy.Chest-m.Sight;
            if(Abs(IEEERemainder(Atan2(delta.X,delta.Z)-m.Facing,2*PI))>.24f)continue;
            Burst(m,enemy);
        }
        // Collect first, resolve second. Simultaneous fire can cost both teams a ticket.
        for(int i=0;i<Slots;i++)
        {
            if(pending[i]<=0)continue;
            var by=Roster[killer[i]];
            Take(by,Roster[i],pending[i],by.Sight,wound[i]);
        }
    }
}
