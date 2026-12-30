using System;
using System.Numerics;

namespace Princeps.Transit;

// Requests for living line troops on the existing roster. There are no
// invisible batteries, gunner spawns, extra magazines or fixed targets here.
// The host keeps the route to each perch and may refuse or revoke a route.
public sealed class AirSection
{
    const int Capacity=32;
    struct Member
    {
        internal long Life,Prior;
        internal int Mask,Prefer,Post;
        internal bool Here;
    }
    readonly Member[] people=new Member[Capacity];
    readonly int[] value=new int[16],order=new int[16];
    int team,open,roster;
    double last,reinforce;
    bool building,valid;
    public int Assigned {get;private set;}
    public int Used {get;private set;}

    public void Begin(double clock,RailSites sites,int side,int threatMask,int openMask)
    {
        valid=double.IsFinite(clock)&&clock>=0&&side is -1 or 1&&sites.Owner==side&&
              (openMask&~15)==0&&(threatMask&~15)==0;
        bool same=valid&&!building&&side==team&&clock>=last&&clock-last<=1;
        open=valid?openMask:0;
        team=valid?side:0;
        if(!same)reinforce=0;
        if(valid&&threatMask!=0)reinforce=clock+1.55;
        last=clock;
        roster=Assigned=Used=0;
        for(int i=0;i<Capacity;i++)
        {
            ref var p=ref people[i];
            p.Prior=same&&p.Here?p.Life:0;
            if(!same)p.Post=-1;
            p.Here=false;
            p.Mask=0;
        }
        building=true;
    }

    // Include ground-only soldiers in the count. Mark a sole point guard,
    // recalled soldier, occupied player or otherwise reserved role unavailable.
    public bool Offer(int slot,long life,bool trained,bool engaged,bool divertible,int allowedMask,int preferred)
    {
        if(!building||!valid)return false;
        if(slot<0||slot>=Capacity||life==0||people[slot].Here||(allowedMask&~15)!=0)
        {
            valid=false;
            return false;
        }
        for(int i=0;i<Capacity;i++)
            if(people[i].Here&&people[i].Life==life){valid=false;return false;}
        ref var p=ref people[slot];
        p.Here=true;
        p.Life=life;
        p.Mask=trained&&!engaged&&divertible?allowedMask&open:0;
        p.Prefer=preferred;
        roster++;
        return true;
    }

    // At most sixteen subsets. Solve the whole matching so that a flexible
    // volunteer cannot prevent a second soldier from covering the other flank.
    void Match(int slot,int capacity)
    {
        ref var g=ref people[slot];
        if(g.Mask==0)return;
        for(int m=14;m>=0;--m)
        {
            if(value[m]<0||BitOperations.PopCount((uint)m)>=capacity)continue;
            for(int j=0;j<4;j++)
            {
                int bit=1<<j;
                if((g.Mask&bit)==0||(m&bit)!=0)continue;
                int next=m|bit;
                int score=value[m]+1000+(j<2?10:0)+(g.Prefer==j?24:0)+
                    (g.Life==g.Prior&&g.Post==j?55:0);
                if(score<=value[next])continue;
                value[next]=score;
                order[next]=order[m]|((slot+1)<<(6*j));
            }
        }
    }

    public int Resolve()
    {
        if(!building)return Assigned;
        building=false;
        int capacity=Math.Clamp(Math.Min(roster/2,roster-3),0,4);
        if(last<reinforce)capacity=Math.Min(capacity,roster>=6?2:1);
        if(!valid||open==0)capacity=0;
        Array.Fill(value,-1);
        value[0]=order[0]=0;
        if(capacity!=0)
            for(int i=0;i<Capacity;i++)Match(i,capacity);
        for(int i=0;i<Capacity;i++)people[i].Post=-1;
        int best=0;
        for(int m=1;m<16;m++)
        {
            if(value[m]<0)continue;
            // One pair on opposite sides beats stacking one ladder.
            int score=value[m]+((m&5)!=0&&(m&10)!=0?192:0);
            if(score<=best)continue;
            best=score;
            Used=m;
        }
        for(int j=0;j<4;j++)
        {
            if((Used&(1<<j))==0)continue;
            int slot=((order[Used]>>(6*j))&63)-1;
            people[slot].Post=j;
            Assigned++;
        }
        return Assigned;
    }

    public int Post(int slot)
        =>!building&&valid&&slot>=0&&slot<Capacity&&people[slot].Here?people[slot].Post:-1;
}
