using System;
using System.Numerics;
using Princeps.Transit;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// Ground positions come from a single complete roster sample, before asking
// the reserve to take custody. Refuse the whole transfer if either file is blocked.
internal sealed class RampFile
{
    internal readonly int[] Members;
    internal readonly Vector3[] Feet;
    internal readonly float[] Delays;
    internal readonly Vector3 Origin;
    internal readonly Quaternion Rotation;
    internal readonly int Entity;

    RampFile(int entity,Ferry ship,int count)
    {
        Entity=entity;
        Origin=ship.Air.Feet;
        Rotation=ship.Air.Rotation;
        Members=new int[count];
        Feet=new Vector3[count];
        Delays=new float[count];
    }

    internal bool SameRamp(Ferry ship)=>ship.Boardable&&!ship.High&&
        DistanceSquared(ship.Air.Feet,Origin)<.015f*.015f&&
        Abs(Quaternion.Dot(ship.Air.Rotation,Rotation))>.99999f;

    internal static Vector3 Lane(int row)=>new Vector3((row&1)==0?-.963f:.963f,0,Cabin.Toe-.08f);

    // During the approach the tracks of the other waiting soldiers must stay
    // outside each swept path. The two sides merge only above the ramp.
    static bool Clear(ReadOnlySpan<Vector3> feet,int used,int who,Vector3 goal)
    {
        var delta=goal-feet[who];
        float d=delta.LengthSquared();
        const float width=.744f;
        for(int i=0;i<feet.Length;i++)
        {
            if(i==who||(used&(1<<i))!=0)continue;
            var p=feet[i]-feet[who];
            float t=d<.00001f?0:Math.Clamp(Dot(p,delta)/d,0,1);
            if((p-delta*t).LengthSquared()<width*width)return false;
        }
        return true;
    }

    internal static RampFile Try(Airlift lift,int entity,ReadOnlySpan<int> ids,ReadOnlySpan<Vector3> boots)
    {
        int n=ids.Length;
        if(entity<=0||boots.Length!=n||!lift.CanCarry(n))return null;
        Span<Vector3> local=stackalloc Vector3[n];
        for(int i=0;i<n;i++)
        {
            if(ids[i]<=0||ids[..i].Contains(ids[i]))return null;
            var p=lift.Ship.In(boots[i]);
            if(!float.IsFinite(p.LengthSquared())||Abs(p.X)>10||Abs(p.Y)>.26f||
               p.Z>Cabin.Toe-.38f||p.Z<Cabin.Toe-19)return null;
            p.Y=0;
            local[i]=p;
        }
        var result=new RampFile(entity,lift.Ship,n);
        Span<int> next=stackalloc int[2]{0,1};
        int used=0;
        float wake=.15f,arrival=.15f;
        for(int i=0;i<n;i++)
        {
            float best=float.MaxValue,trip=0;
            int who=-1,side=0;
            for(int s=0;s<2;s++)
            {
                if(next[s]>=n)continue;
                var goal=Lane(s);
                for(int j=0;j<n;j++)
                {
                    if((used&(1<<j))!=0)continue;
                    float length=Distance(local[j],goal);
                    float cost=length+.22f*(next[s]/2);
                    if(cost>=best||!Clear(local,used,j,goal))continue;
                    best=cost;
                    trip=length/3.84f;
                    who=j;
                    side=s;
                }
            }
            if(who<0)return null;
            int row=next[side];
            next[side]+=2;
            used|=1<<who;
            result.Members[row]=ids[who];
            result.Feet[row]=local[who];
            // Give a trailing soldier at least one body length even when
            // its path to the toe is much shorter than the preceding path.
            wake=Max(wake,arrival-trip);
            result.Delays[row]=wake;
            arrival=wake+trip+.52f;
            wake+=.47f;
        }
        return result;
    }
}
