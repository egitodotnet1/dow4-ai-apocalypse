using System;
using System.Collections.Generic;
using System.Numerics;
using Princeps.Transit;

namespace Princeps.Sunreach;

// One stable UV chart per impact. Each edge follows exactly the two faces of
// that grid square, even where a later settlement changes the adjoining rim.
internal sealed class Sinter
{
    readonly HashSet<int> present=new(512);
    readonly List<Region> keys=new(512);
    readonly record struct Region(int Corner,GroundStrike Strike);
    internal int Count=>keys.Count;
    internal const int Size=2048;
    internal const int Chain=5592432;
    internal const float HeightBias=.012f;
    internal void Touch(Sand map)
    {
        if(!map.Strike.Accepted||map.Fraction<=0)return;
        int endX=map.X0+map.Span-1,endZ=map.Z0+map.Span-1;
        for(int i=map.X0;i<endX;i++)
        for(int j=map.Z0;j<endZ;j++)
        {
            if(!(Changed(i,j)||Changed(i+1,j)||Changed(i,j+1)||Changed(i+1,j+1)))continue;
            int id=i*Sand.Grid+j;
            if(present.Add(id))keys.Add(new(id,map.Strike));
        }
        bool Changed(int x,int z)=>MathF.Abs(map.SampleAt(x,z)-map.OriginalAt(x,z))>.00001f;
    }
    internal int Index(int cell,int corner)=>keys[cell].Corner+(corner&1)*Sand.Grid+(corner>>1);
    internal Vector2 Chart(int cell,float x,float z)
    {
        var s=keys[cell].Strike;
        var p=new Vector3(x,0,z);
        float t=s.Along(p)-s.Length;
        // Keep the point of first penetration registered to the broken
        // hull. A shortened landing has less space on the far shoulder.
        float v=t<0?50f/MathF.Max(1,s.Length-2):s.Breach?1.37f:s.Length<49?2.48f:1.14f;
        float u=s.Breach?1.53f:1.08f;
        return new(.5f+s.Across(p)*(u/112f),.5f+t*(v/112f));
    }
}
