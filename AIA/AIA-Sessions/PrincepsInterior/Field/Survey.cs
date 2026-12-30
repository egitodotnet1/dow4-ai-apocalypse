using System;
using System.Collections.Generic;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Bounded route selection for the motion trial. A grid sample only proposes where to try walking.
// Every step still goes through the ordinary motor, terrain, clearance and collision checks.
public sealed class Survey
{
    readonly int nx,nz;
    readonly float step;
    readonly Vector3 lower;
    readonly float[] ground;
    readonly bool[] blocked;
    public int Count=>ground.Length;
    public int Measured {get;private set;}
    public int Open {get;private set;}
    public int Connected {get;private set;}
    public int Rejected {get;private set;}
    public int Target {get;private set;}=-1;
    public bool Done=>Measured==Count;
    public int Rows=>nz;
    public int Columns=>nx;
    public Vector3 Origin=>lower;
    public float SampleSpacing=>step;
    public string ReadRow(int row)
    {
        if(!Done || (uint)row>=nz || !BitConverter.IsLittleEndian)throw new ArgumentException("Grid is not ready");
        var bytes=new byte[4*nx];
        Buffer.BlockCopy(ground,row*bytes.Length,bytes,0,bytes.Length);
        return Convert.ToBase64String(bytes);
    }
    public Survey(Vector3 corner,float width,float depth,float resolution)
    {
        if(!float.IsFinite(width+depth+resolution+corner.LengthSquared()) || resolution<.5f ||
           width<resolution*2 || depth<resolution*2 || width/resolution>320 || depth/resolution>320)
            throw new ArgumentException("Survey volume");
        nx=(int)(width/resolution);nz=(int)(depth/resolution);
        step=resolution;lower=corner+new Vector3(.5f*(width-(nx-1)*step),0,.5f*(depth-(nz-1)*step));
        ground=new float[nx*nz];Array.Fill(ground,float.NaN);
        blocked=new bool[Count];
    }
    public Vector3 Point(int i)=>new(lower.X+(i%nx)*step,ground[i],lower.Z+(i/nx)*step);
    public Vector3 Query()
    {
        if(Done) throw new InvalidOperationException("Finished survey");
        var point=Point(Measured);point.Y=0;return point;
    }
    public void Answer(bool supported,float height)
    {
        if(Done) throw new InvalidOperationException("No question");
        if(supported && float.IsFinite(height)) {ground[Measured]=height;Open++;}
        Measured++;
    }
    public void Reject(int i)
    {
        if((uint)i>=Count || blocked[i]) return;
        blocked[i]=true;Rejected++;
    }
    bool Legal(int key)=>(uint)key<Count && float.IsFinite(ground[key]) && !blocked[key];
    public List<int> Plan(Vector3 start,Vector3 basePoint,bool back=false)
    {
        Target=-1;Connected=0;
        var result=new List<int>();
        if(!Done || !float.IsFinite(start.LengthSquared()+basePoint.LengthSquared())) return result;
        int source=-1;
        float closest=step*step*12;
        for(int j=0;j<Count;j++)
        {
            if(!Legal(j)) continue;
            float distance=DistanceSquared(Point(j),start);
            if(distance<closest) {source=j;closest=distance;}
        }
        if(source<0) return result;
        var parent=new int[Count];Array.Fill(parent,-1);
        var queue=new int[Count];
        int head=0,end=1;queue[0]=source;parent[source]=source;
        float best=float.NegativeInfinity;
        while(head<end)
        {
            int active=queue[head++];
            var cell=Point(active);
            float rank=DistanceSquared(cell,basePoint);
            if(back) rank=-rank;
            if(rank>best) {best=rank;Target=active;}
            for(int dz=-1;dz<=1;dz++) for(int dx=-1;dx<=1;dx++)
            {
                int x=active%nx+dx,y=active/nx+dz;
                if((uint)x>=nx || (uint)y>=nz) continue;
                int next=y*nx+x;
                if(!Legal(next) || parent[next]>=0) continue;
                bool diagonal=dx!=0 && dz!=0;
                if(diagonal && (!Legal(active+dx) || !Legal(active+dz*nx))) continue;
                if(Math.Abs(ground[active]-ground[next])>step*(diagonal?.89f:.63f)) continue;
                parent[next]=active;queue[end++]=next;
            }
        }
        Connected=end;
        if(Target<0) return result;
        for(int k=Target;k!=source;k=parent[k]) result.Add(k);
        result.Reverse();
        return result;
    }
}
