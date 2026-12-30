using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Sunreach.Footways;

namespace Princeps.Sunreach;

internal sealed partial class Boarders
{
    internal int Decisions, Stalled;
    internal float Closest=float.MaxValue;
    static int Index(Marine m,int post)=>(m.Side>0?0:Atlas.Controls)+post;
    static int Home(Marine m)=>m.Side>0?0:3;

    int westHeld,eastHeld;
    internal int CounterOrders,ReserveOrders;

    // Only the four public flag signals and the squad's own orders are available.
    // Stagger responses so a change of control doesn't turn the whole column at once.
    void ReadSignals()
    {
        int west=0,east=0;
        foreach(var p in Match.Sites)
        {
            if(p.Power)continue;
            if(p.Safe(1))west++;
            else if(p.Safe(-1))east++;
        }
        bool change=(west>=3)!=(westHeld>=3)||(east>=3)!=(eastHeld>=3);
        westHeld=west;
        eastHeld=east;
        if(!change)return;
        foreach(var m in Roster)
        {
            if(m.Player||!m.OnBoard||m.Recalled||m.Post<0||m.Focus>=0||m.Pair==2)continue;
            if((m.Side>0?west: east)==3&&m.Post<PostCount)
            {
                // Keep the closest defenders of the three held flags in
                // position while extra troops can cover the exterior.
                if(Match.Sites[m.Post].Safe(m.Side)&&Routes.Range(m.Post,m.Cell)<7)
                    m.Hold=Max(m.Hold,Time+6.5f);
            }
            if((m.Side>0?east:west)<3||m.Post==Home(m))continue;
            m.Reassign=Min(m.Reassign,Time+.65f+.18f*(m.Slot/2));
        }
    }

    float Priority(Marine m,ControlPoint p,int others)
    {
        int held=m.Side>0?westHeld:eastHeld;
        int rival=m.Side>0?eastHeld:westHeld;
        if(p.Power||m.Pair==2&&!Match.Powered(m.Side))return 0;
        bool own=p.Safe(m.Side);
        bool attack=p.Safe(-m.Side);
        // Keep one sentry when leaving would expose a narrow majority.
        if(own)
            return held==3&&others==0&&m.Post==p.Id&&m.Garrison?8.2f:0;
        if(p.Flag==m.Side&&held==2)return others<2?2.4f:.5f;
        if(rival>=3&&attack)return others<2?2.8f:.75f;
        if(held==2&&others<2)return 1.8f;
        if(rival==2&&attack&&others<2)return 1.05f;
        return 0;
    }

    // Split the first two pairs between the near court and the shared lane.
    // Follow-on pairs favour power and the high nave, then react to actual flags.
    int Objective(Marine m)
    {
        int preferred=m.Pair switch {0=>Home(m),1=>1,2=>4,_=>2};
        int best=-1;
        float score=float.MinValue;
        foreach(var point in Match.Sites)
        {
            int i=point.Id;
            float distance=Routes.Range(i,m.Cell);
            if(!float.IsFinite(distance))continue;
            int count=pressure[Index(m,i)]-(m.Post==i?1:0);
            float value=point.Flag==m.Side?(point.Safe(m.Side)?0:6):point.Flag==0?4.5f:5.1f;
            value+=Priority(m,point,count);
            value+=point.Power&&Match.Powered(-m.Side)?1:0;
            if(point.Contested)value+=1.2f;
            if(preferred==i)value+=Time-m.Born<65?4.4f:1.35f;
            if(count==1&&i==preferred)value+=1.5f;
            if(point.Safe(m.Side)&&count==0&&i==Home(m)&&m.Pair==0)value+=4.9f;
            value-=Min(distance,280)*.0135f+Max(0,count-1)*2.6f;
            if(m.Post==i&&!point.Safe(m.Side))value+=1.8f;
            if(value>score){score=value;best=i;}
        }
        if(best<0)throw new InvalidOperationException("No route to a control room");
        return best;
    }

    void Orders(Marine m)
    {
        if(m.Post>=0&&m.Reassign>Time)return;
        int next=Objective(m);
        if(next!=m.Post)
        {
            if(m.Post>=0)pressure[Index(m,m.Post)]--;
            pressure[Index(m,next)]++;
            if(next<PostCount)
            {
                if((m.Side>0?eastHeld:westHeld)>=3&&Match.Sites[next].Safe(-m.Side))CounterOrders++;
                if((m.Side>0?westHeld:eastHeld)==2&&!Match.Sites[next].Safe(m.Side))ReserveOrders++;
            }
            m.Assignments++;
            m.Hold=0;
            m.Post=next;
            m.Garrison=false;
            Decisions++;
        }
        m.Reassign=Time+5.75f+3.75f*Draw();
    }

    Vector3 Avoid(Marine m)
    {
        Vector3 bias=m.Advance*.6f;
        foreach(var mate in Roster)
        {
            if(m==mate||!mate.OnBoard)continue;
            Vector3 d=m.Feet-mate.Feet;
            if(Abs(d.Y)>1.6f)continue;
            d.Y=0;
            float gap=d.Length();
            if(gap>=2.4f||gap<.001f)continue;
            float need=Max(0,2.4f-gap);
            bias+=d*(need/gap);
            // Both people keep right when meeting head on.
            if(Dot(m.Advance,mate.Advance)<-.2f)bias+=Cross(UnitY,m.Advance)*need*2;
        }
        return bias;
    }

    bool Room(Marine m,Vector3 at)
    {
        if(GuardRamp?.Queued(m,at)==true)return false;
        foreach(var other in Roster)
        {
            if(m==other||!other.OnBoard)continue;
            Vector3 d=other.Feet-at;
            if(d.Y>=m.Height||d.Y<=-other.Height)continue;
            float min=m.Radius+other.Radius+.035f;
            // Never run the muzzle into an opponent during the scan interval.
            // A player approaching with the dagger still uses physical contact.
            if(other.Player&&m.Side!=other.Side&&Abs(d.Y)<.98f)
                min=Max(min,1.86f);
            float gap=d.X*d.X+d.Z*d.Z;
            if(gap>=min*min)continue;
            // A player can press into a lane. A movement increasing separation
            // must remain legal even while that actor's radius overlaps ours.
            var before=other.Feet-m.Feet;
            if(before.X*before.X+before.Z*before.Z>=gap-1e-6f)return false;
        }
        return true;
    }

    int Bypass(Marine m,Vector3 bias)
    {
        float best=float.MaxValue;
        int candidate=0;
        foreach(var (x,z) in Atlas.Directions)
        {
            if(!Routes.Adjacent(m.Cell,x,z,out int trial))continue;
            Vector3 p=Routes.Floor[trial].Position*Scale;
            if(!Room(m,p))continue;
            float offset=Routes.Cost[m.Post][trial]-Routes.Cost[m.Post][m.Cell];
            var d=Normalize(p-Routes.Floor[m.Cell].Position*Scale);
            float score=offset-3.75f*Dot(d,bias)-3*Dot(d,Cross(UnitY,m.Advance));
            if(score<best){best=score;candidate=trial;}
        }
        return candidate;
    }

    float March(Marine m,float length)
    {
        float travelled=0;
        Vector3 start=m.Feet,bias=Avoid(m);
        for(int i=0;i<10&&length>.0001f;i++)
        {
            if(m.Next==0)m.Next=Routes.Next(m.Cell,m.Post,bias);
            if(m.Next==0)break;
            Vector3 goal=Routes.Floor[m.Next].Position*Scale;
            if(!Room(m,goal))
            {
                if(m.Blocked<.22f)break;
                // Finish a partial step back to its safe centre before changing
                // direction. Never cut directly between two unconnected cells.
                var here=Routes.Floor[m.Cell].Position*Scale;
                if(DistanceSquared(here,m.Feet)>1e-6f)
                {
                    if(!Room(m,here))break;
                    m.Next=m.Cell;goal=here;
                }
                else
                {
                    m.Next=Bypass(m,bias);
                    if(m.Next==0)break;
                    goal=Routes.Floor[m.Next].Position*Scale;
                }
            }
            Vector3 dir=goal-m.Feet;
            float span=dir.Length();
            float step=Min(span,length);
            var at=span>length?m.Feet+dir*(length/span):goal;
            if(!Room(m,at))break;
            m.Feet=at;
            travelled+=step;
            length-=step;
            if(step<span)break;
            m.Cell=m.Next;
            m.Next=0;
        }
        if(travelled>.001f)
        {
            var delta=m.Feet-start;
            if(delta.LengthSquared()>1e-6f)m.Advance=Normalize(delta);
            m.Passed+=travelled;
            m.Stride+=travelled;
        }
        return travelled;
    }

    void MoveSquads()
    {
        ReadSignals();
        WatchOrders();
        Array.Clear(pressure,0,pressure.Length);
        foreach(var m in Roster)
            if(m.OnBoard&&m.Post>=0)pressure[Index(m,m.Post)]++;
        for(int step=0;step<Slots-1;step++)
        {
            int index=(step+StepIndex)%(Slots-1);
            var m=Roster[index];
            if(!m.OnBoard)continue;
            m.Previous=m.Feet;
            m.PriorStride=m.Stride;
            if(Time-m.LandedAt<(m.Side>0?.32f:.51f))continue;
            if(m.Recalled){Withdraw(m);continue;}
            if(m.Watch>=0){MoveToWatch(m);continue;}
            Orders(m);
            var point=Match.Sites[m.Post];
            float remain=Routes.Range(m.Post,m.Cell);
            float hold=(m.Slot&2)==0?.78f:1.93f;
            bool occupied=remain<hold||remain<2.85f&&m.Blocked>.5f;
            if(occupied)
            {
                if(!m.Garrison)m.Hold=Time+4+Draw()*2;
                m.Garrison=true;
                if(point.Safe(m.Side)&&Time>=m.Hold)m.Reassign=Math.Min(m.Reassign,Time+.9f);
            }
            bool aiming=m.Focus>=0&&Roster[m.Focus].OnBoard;
            // Preserve spacing during reload, even in the last few metres
            // before a flag. The flag can change hands once the line clears.
            float pace=occupied?0:aiming?(remain<6?1.6f:.85f):m.Side>0?5.25f:5.06f;
            if(aiming)
            {
                float holdFireLine=m.Side>0?6.15f:4.95f;
                float distance=Distance(m.Feet,Roster[m.Focus].Feet);
                // Move during the gap after a burst. Close a long firing
                // lane toward the objective only if the next step is safe.
                if(!occupied&&(m.Cool>.27f||m.Reload>.35f)&&distance>holdFireLine+2)
                    pace=Min(remain*1.4f,m.Side>0?2.95f:4.4f);
                pace=Min(pace,Max(0,(distance-holdFireLine)*1.4f));
            }
            m.Move+=Math.Clamp(pace-m.Move,-22*Step,15*Step);
            float length=m.Move*Step;
            float went=length>.0001f?March(m,length):0;
            if(went<.02f&&pace>0)
            {
                m.Blocked+=Step;
                if(m.Blocked>1)
                {
                    Stalled++;
                    if(m.Blocked>4.5f)m.Reassign=Time;
                }
            }
            else if(went>.043f||pace==0)m.Blocked=0;
            if(aiming)m.Face(Roster[m.Focus].Chest-m.Sight,Step);
            else if(went>.001f)m.Face(m.Advance,Step);
            else if(m.Garrison)m.Face(Routes.Center[m.Side>0?6:5]-m.Feet,Step);
        }
    }
}
