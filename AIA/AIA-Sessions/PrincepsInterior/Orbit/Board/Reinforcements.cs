using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

internal readonly record struct EntrySite(int Objective,int Cell,Vector3 Foot,float Yaw);
internal enum EntryState { Free, Disputed, Closed, Unsafe, Occupied, Ended }

internal sealed partial class Boarders
{
    // Only a fully held, uncontested flag can supply a new body.
    // A station is a local point on this hull, never a world position cached by the UI.
    const float Exclusion=12;
    const float WatchRange=32;
    const int PostCount=4;

    internal EntryState Reinforcement(int team,int point,Acolyte priest,out EntrySite site)
    {
        site=default;
        if(Match.Result!=Outcome.Open)return EntryState.Ended;
        if((uint)point>=PostCount||team!=1&&team!=-1)return EntryState.Closed;
        var flag=Match.Sites[point];
        if(!flag.Safe(team))
        {
            if(flag.Contested||flag.Flag==team)return EntryState.Disputed;
            return EntryState.Closed;
        }
        var centre=Routes.Center[point];
        foreach(var other in Roster)
            if(other.OnBoard&&other.Side!=team&&DistanceSquared(other.Feet,centre)<Exclusion*Exclusion)
                return EntryState.Unsafe;

        // Positions on the connected all-body floor. Prefer a step to one side
        // of the objective so a player never arrives in the middle of the squad.
        EntryState failure=EntryState.Occupied;
        for(int ring=0;ring<4;ring++)
        {
            int sides=ring==3?1:12;
            float reach=ring switch{0=>1.72f,1=>2.58f,2=>.86f,_=>0};
            for(int j=0;j<sides;j++)
            {
                float angle=j*2*PI/sides+point*.62f;
                var probe=centre+new Vector3(Sin(angle)*reach,0,Cos(angle)*reach);
                int cell=ring==3?Routes.At[point]:Routes.Pick(probe,.24f);
                if(cell==0||Routes.Fit[cell]!=255||Routes.Range(point,cell)>3.45f)continue;
                Vector3 feet=Routes.Floor[cell].Position*Footways.Scale;
                if(Abs(centre.Y-feet.Y)>.32f||priest.Gap(feet)<.25f||Point(feet,cell)!=point||
                    !Open(Owner,feet,.36f))continue;
                var sight=feet+UnitY*1.61f;
                if(Exposed(team,feet,sight))
                {
                    failure=EntryState.Unsafe;
                    continue;
                }
                var forward=centre-feet;
                forward.Y=0;
                if(forward.LengthSquared()<.01f)forward=team>0?UnitZ:-UnitZ;
                float yaw=Atan2(forward.X,forward.Z);
                // The centre is often occupied by the soldier who captured it.
                // Give the new arrival a usable view past that soldier's pack.
                for(int turn=0;turn<8;turn++)
                {
                    float facing=yaw+((turn+1)/2)*(turn%2==0?1:-1)*PI/4;
                    forward=new Vector3(Sin(facing),0,Cos(facing));
                    if(!Lane(feet,forward,point,priest))continue;
                    if(Shell.Trace(sight,forward,2.52f,.16f)<2.51f)continue;
                    site=new(point,cell,feet,Atan2(forward.X,forward.Z)*180/PI);
                    return EntryState.Free;
                }
            }
        }
        return failure;
    }

    bool Lane(Vector3 feet,Vector3 forward,int point,Acolyte priest)
    {
        for(int i=1;i<=4;i++)
        {
            var step=feet+forward*(i*.32f);
            int next=Routes.Pick(step,.18f);
            if(next==0||Routes.Range(point,next)>5.02f||Routes.Fit[next]!=255||
                Abs(feet.Y-Routes.Floor[next].Position.Y*Footways.Scale)>.27f||
                !Open(Owner,step,.34f)||!priest.Allows(feet,step))return false;
        }
        foreach(var other in Roster)
        {
            if(!other.OnBoard||other.Player)continue;
            var d=other.Feet-feet;
            if(d.Y>1.82f||d.Y< -other.Height)continue;
            d.Y=0;
            float along=Dot(d,forward);
            if(along<0||along>2.74f)continue;
            float width=other.Radius+.42f+.14f*along;
            if((d-forward*along).LengthSquared()<width*width)return false;
        }
        return true;
    }

    bool Exposed(int team,Vector3 feet,Vector3 sight)
    {
        foreach(var other in Roster)
        {
            if(!other.OnBoard||other.Side==team)continue;
            if(DistanceSquared(other.Feet,feet)<Exclusion*Exclusion)return true;
            var line=sight-other.Sight;
            float d=line.Length();
            if(d<WatchRange&&Shell.Trace(other.Sight,line/d,d,.015f)>=d-.03f)return true;
        }
        return false;
    }
}
