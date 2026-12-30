using System;
using System.Collections.Generic;
using System.Numerics;
using static Princeps.Sunreach.Footways;

namespace Princeps.Sunreach;

// Only the survey driver and walking crew use the pathfinder.
// A player uses the free controller, with collisions on the same surface field.
public sealed class Pathfinder
{
    readonly Footways field;
    readonly int[] via,seen;
    readonly float[] cost;
    int run;
    readonly PriorityQueue<int,float> open=new();
    static readonly (int x,int z)[] Deltas={
        (1,0),(-1,0),(0,-1),(0,1),(-1,-1),(-1,1),(1,-1),(1,1)
    };

    public Pathfinder(Footways map)
    {
        field=map;
        via=new int[field.Count+1];
        seen=new int[via.Length];
        cost=new float[via.Length];
    }

    public int[] Regions(out List<int> population,float height=Stand)
    {
        var labels=new int[via.Length];
        var pending=new Queue<int>();
        population=new(){0};
        for(int i=1;i<labels.Length;i++)
        {
            if(labels[i]!=0 || !field[i].Able(height))continue;
            int region=population.Count;
            labels[i]=region;
            pending.Enqueue(i);
            int total=0;
            while(pending.TryDequeue(out int j))
            {
                total++;
                foreach(var (x,z) in Deltas)
                {
                    if(!field.Enter(j,x,z,height,out int k)||labels[k]!=0)continue;
                    labels[k]=region;
                    pending.Enqueue(k);
                }
            }
            population.Add(total);
        }
        return labels;
    }

    public List<int> Route(int start,int goal,float height=Stand)
    {
        if(start==0 || goal==0 || !field[start].Able(height) || !field[goal].Able(height))
            return new();
        ++run;
        open.Clear();
        cost[start]=0; via[start]=0; seen[start]=run;
        open.Enqueue(start,0);
        var target=field[goal].Position;
        while(open.TryDequeue(out int i,out _))
        {
            if(i==goal)return Corners(i,height);
            if(seen[i]==-run)continue;
            seen[i]=-run;
            Vector3 p=field[i].Position;
            foreach(var (x,z) in Deltas)
            {
                if(!field.Enter(i,x,z,height,out int j)||seen[j]==-run)continue;
                ref readonly Site c=ref field[j];
                Vector3 next=c.Position;
                float congestion=MathF.Max(0,.33f-c.Margin);
                float g=cost[i]+(1+congestion*6)*Vector3.Distance(next,p);
                if(seen[j]==run && cost[j]<=g)continue;
                cost[j]=g;via[j]=i;seen[j]=run;
                open.Enqueue(j,g+Vector3.Distance(next,target));
            }
        }
        return new();
    }

    List<int> Corners(int last,float height)
    {
        var path=new List<int>();
        for(int i=last;i!=0;i=via[i])path.Add(i);
        path.Reverse();
        var result=new List<int>{path[0]};
        int from=0;
        while(from<path.Count-1)
        {
            int to=from+1;
            for(int b=Math.Min(from+144,path.Count-1);b>to;b--)
            {
                float slack=MathF.Min(.314f,MathF.Min(field[path[b]].Margin,field[path[from]].Margin));
                if(!field.Straight(path[from],path[b],height,slack))continue;
                to=b;
                break;
            }
            result.Add(path[to]);
            from=to;
        }
        return result;
    }
}
