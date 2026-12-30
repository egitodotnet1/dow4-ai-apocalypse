using System;
using System.Numerics;
using Princeps.Transit;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Sunreach;

// Each person walks back to the exact point where DW4 last saw that ID.
// Return seat numbers can differ after contact. Work out the route from the
// assigned side of the ramp around people who will already be standing outside.
internal sealed class ApronExit
{
    const float Clear=.732f;
    const int Corners=12;
    internal readonly Vector3[] Points;
    internal Vector3 Goal=>Points[^1];
    internal int Next;
    internal Vector3 Target=>Points[Next];
    internal bool Last=>Next==Points.Length-1;
    internal float Wake;
    internal ApronExit(Vector3[] points)=>Points=points;

    static bool Open(Vector3 a,Vector3 b,ReadOnlySpan<Vector3> waiting)
    {
        var delta=b-a;
        float span=delta.LengthSquared();
        foreach(var foot in waiting)
        {
            var to=foot-a;
            float t=span>1e-8f?Math.Clamp(Dot(to,delta)/span,0,1):0;
            if((to-t*delta).LengthSquared()<Clear*Clear)return false;
        }
        return true;
    }

    // Visibility graph around no more than nine stationary people on the
    // surveyed level apron. No grid rounding at either end of the route.
    internal static Vector3[] Plan(Vector3 gate,Vector3 dest,ReadOnlySpan<Vector3> waiting)
    {
        if(waiting.Length>9)throw new ArgumentOutOfRangeException(nameof(waiting));
        if(Open(gate,dest,waiting))return new[]{dest};
        int max=waiting.Length*Corners+2;
        Span<Vector3> p=stackalloc Vector3[max];
        p[0]=gate;p[1]=dest;
        int n=2;
        foreach(var foot in waiting)
        for(int i=0;i<Corners;i++)
        {
            float a=2*PI*i/Corners;
            var point=foot+.804f*new Vector3(Cos(a),0,Sin(a));
            if(point.Z>Cabin.Toe-.16f||point.Z<Cabin.Toe-19||Abs(point.X)>10||
               !Open(point,point,waiting))continue;
            p[n++]=point;
        }
        Span<float> cost=stackalloc float[n];
        Span<int> link=stackalloc int[n];
        Span<bool> seen=stackalloc bool[n];
        cost.Fill(float.PositiveInfinity);
        seen.Clear();
        cost[0]=0;
        for(int iter=0;iter<n;iter++)
        {
            int at=-1;
            float best=float.PositiveInfinity;
            for(int i=0;i<n;i++)if(!seen[i]&&cost[i]<best){best=cost[i];at=i;}
            if(at<0)return null;
            if(at==1)
            {
                int count=0;
                for(int j=1;j!=0;j=link[j])count++;
                var path=new Vector3[count];
                for(int j=1;j!=0;j=link[j])path[--count]=p[j];
                return path;
            }
            seen[at]=true;
            for(int i=1;i<n;i++)
            {
                if(seen[i])continue;
                float d=best+Distance(p[i],p[at]);
                if(d>=cost[i]||!Open(p[at],p[i],waiting))continue;
                cost[i]=d;
                link[i]=at;
            }
        }
        return null;
    }

    internal static Vector3 Origin(int row)=>new((row&1)==0?-.825f:.825f,0,Cabin.Toe);

    // The body ahead needs room to clear a crossing even if its destination
    // is across the opposite file. Paths with no crossing can run together.
    internal static float Lag(ApronExit prior,int priorRow,Vector3[] path,int row)
    {
        float passed=0,lag=0;
        var start=Origin(priorRow);
        foreach(var finish in prior.Points)
        {
            float length=Distance(start,finish);
            int frames=(int)Ceiling(length/.15f);
            for(int i=0;i<=frames;i++)
            {
                float s=frames==0?1:(float)i/frames;
                var at=Lerp(start,finish,s);
                float run=0;
                var a=Origin(row);
                foreach(var b in path)
                {
                    var d=b-a;
                    float t=d.LengthSquared()<1e-6f?0:Math.Clamp(Dot(d,at-a)/d.LengthSquared(),0,1);
                    if(DistanceSquared(at,a+t*d)<.92f*.92f)
                        lag=Max(lag,(passed+length*s-run-d.Length()*t)/3.84f+.54f);
                    a=b;
                    run+=d.Length();
                }
            }
            passed+=length;
            start=finish;
        }
        return lag;
    }
}

internal sealed partial class Airlift
{
    RampFile muster;
    internal int HomePaths {get;private set;}
    internal int Fallbacks {get;private set;}

    void PlanReturn(bool occupied)
    {
        bool exact=muster!=null&&muster.SameRamp(Ship);
        Span<Vector3> settled=stackalloc Vector3[Seats.Length];
        int used=0;
        float wake=occupied?1.15f:.16f;
        for(int row=Count-1;row>=0&&exact;row--)
        {
            var q=Seats[row];
            int id=Array.IndexOf(muster.Members,q.Member);
            if(!q.Present||id<0){exact=false;break;}
            var target=muster.Feet[id];
            var gate=ApronExit.Origin(row);
            var path=ApronExit.Plan(gate,target,settled[..used]);
            if(path==null){exact=false;break;}
            foreach(var next in path)
            {
                var a=Ship.Out(gate);
                var b=Ship.Out(next);
                var ground=World.Land;
                if(ground.Molten(b)||Abs(ground.Terrain(b.X,b.Z)-b.Y)>.068f||
                    !ground.Clearance(a,b,1.82f,.326f)){exact=false;break;}
                gate=next;
            }
            if(!exact)break;
            for(int i=row+1;i<Count;i++)
            {
                var previous=Seats[i].Exit;
                wake=Max(wake,previous.Wake+ApronExit.Lag(previous,i,path,row));
            }
            q.Exit=new ApronExit(path){Wake=wake};
            settled[used++]=target;
            wake+=.53f;
        }
        if(muster!=null&&!exact)Fallbacks++;
        HomePaths=exact?used:0;
        foreach(var q in Seats)if(q.Present)
        {
            if(!exact)q.Exit=null;
            q.Wake=q.Exit?.Wake??((occupied?1.15f:.16f)+(Count-q.Row-1)*.53f);
        }
    }
}
