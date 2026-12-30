using System;
using System.Numerics;
using Princeps.Field;
using static Princeps.Sunreach.Footways;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Sunreach;

// Deliberate jumps can leave a high walk and land on a lower walk in the
// same rigid frame. The floor lookup alone cannot tell a lower gallery
// from an open stairwell, a blocked roof, or the back face of a flying rib.
internal sealed partial class Motor
{
    internal int DeckDrops,EdgeStops;
    internal bool OverEdge {get;private set;}
    float beyond;
    Vector3 toward;
    float well,clearSpeed;
    bool CanCrossEdge(Vector3 start,Vector3 dir,float reach,float height,float radius)
    {
        // Bound both a tapped and a held jump over the rail. Starting on
        // the way down is only legal if the boots will clear its far edge.
        float v=Pilot.Rise;
        clearSpeed=Max(3.66f,Dot(Pilot.Speed,dir));
        float t=reach/clearSpeed;
        if(t>.329f)return false;
        int n=(int)Ceiling(t/.045f);
        var a=start;
        for(int i=1;i<=n;i++)
        {
            float u=t*(i/(float)n);
            float gravity=Runner.Gravity*.5f*u*u;
            var b=start+dir*(u*clearSpeed)+UnitY*(v*u-gravity);
            if(!Across(a,b,height+(v>0?gravity:0)+.008f,radius))return false;
            a=b;
        }
        return true;
    }

    void ResetEdge(){OverEdge=false;beyond=0;}
    int LowSite(Vector3 at,float upper,float height)
    {
        const float down=17.48f;
        int i=SiteAt(at,upper-down/2,down/2-.095f,height);
        if(i==0)return 0;
        float lower=Map[i].Level*Scale;
        if(lower>upper-.36f)return 0;
        return i;
    }

    // Before leaving the supported cell require a nearby, genuinely
    // traversable column, clear right down to the lower stair or flagstone.
    bool StairColumn(Vector3 p,float top,float height,float size)
    {
        // The walk mesh uses the incline through the treads. The real
        // tread can stand above its interpolated support by one riser.
        // Test the local step band at boot width and the full body above.
        if(!Cap(p,.352f,out float y)||Abs(y-p.Y)>.256f)return false;
        var basePoint=p;
        basePoint.Y=Max(y,p.Y)+.105f;
        return Room(basePoint,top,height,size);
    }

    bool Lower(Vector3 start,Vector3 dir,float height,float size)
    {
        float floor=Pilot.Floor;
        if(start.Y<floor+.267f||Pilot.Rise< -2.72f||!float.IsFinite(dir.X+dir.Z))return false;
        float tip=0;
        for(int i=1;i<=18;i++)
        {
            float distance=i*.065f;
            var p=start+dir*distance;
            if(!ClearStep(start,p,height))return false;
            int site=LowSite(p,floor,height);
            if(site==0)continue;
            p.Y=Map.Ground(p/Scale,site)*Scale;
            if(p.Y>=floor-.36f||!StairColumn(p,start.Y+.16f,height,size))continue;
            Vector3 side=Cross(UnitY,dir);
            bool hasSpace=true;
            for(int j=-1;j<=1;j++)
            {
                var toe=p+dir*.155f+side*(.161f*j);
                if(SiteAt(toe,p.Y,.269f,height)==0)hasSpace=false;
            }
            if(!hasSpace)continue;
            if(!CanCrossEdge(start,dir,distance,height,size))return false;
            tip=distance;
            well=p.Y;
            break;
        }
        if(tip==0)return false;
        OverEdge=true;
        beyond=tip;
        toward=dir;
        DeckDrops++;
        return true;
    }

    public bool EdgeStep(Vector3 start,Vector3 delta,out Vector3 destination,out float support)
    {
        destination=start;
        support=Pilot.Floor;
        if(!OnDeck||Pilot.Suspended||Pilot.Climbing||Pilot.Grounded||Pilot.Dodging)return false;
        float length=delta.Length();
        if(!OverEdge&&length<.00001f)return false;
        float body=1.82f*Pilot.BodyScale;
        float size=Min(.334f,Max(Radius,Pilot.Radius*.76f));
        if(!OverEdge)
        {
            var p=start+delta;
            if(SiteAt(p,support,.213f,Pilot.Height)!=0||Pilot.AirCount==0)return false;
            if(!Lower(start,delta/length,body,size)){EdgeStops++;return false;}
        }
        if(beyond>0)
        {
            // Finish clearing at most one shoulder's width past the rail
            // before returning lateral input. Vertical motion always stays
            // on the original jump/gravity clock, including the second jump.
            float step=Min(beyond,clearSpeed*Runner.Interval);
            var next=start+toward*step;
            if(!ClearStep(start,next,body))return true;
            destination=next;
            beyond=Max(0,beyond-step);
            if(beyond==0)support=well;
            return true;
        }
        if(length<=.00001f)return true;
        var target=start+delta;
        int cell=SiteAt(target,support,.17f,Pilot.Height);
        if(cell==0)return true;
        float h=Map.Ground(target/Scale,cell)*Scale;
        if(!float.IsFinite(h)||h>start.Y+.075f||Abs(h-support)>.145f)return true;
        var pad=new Vector3(target.X,h,target.Z);
        if(!StairColumn(pad,Max(start.Y,h),Pilot.Height,size)||!ClearStep(start,target,Pilot.Height))return true;
        target.Y=Max(h,start.Y);
        destination=target;
        support=h;
        return true;
    }

    public void EdgeEnd()=>ResetEdge();
}
