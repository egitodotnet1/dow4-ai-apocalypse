using System;
using System.IO;
using System.Numerics;
using Princeps.Field;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Transit;

// Local +Z goes forward. All locations are relative to the skid midpoint.
// Door, extension and threshold are driven from the same input as the graphics.
internal sealed class Cabin : ISupport
{
    internal const float Floor=2.39f, Hinge=-3.45f, Toe=-9.50f, FloorEnd=3.79f, Threshold=3.18f;
    internal const float Inside=1.71f, Hatch=1.284f, TopBeam=5.531f;
    internal static readonly Vector3 PilotEye=new(0,5.493f,9.163f);
    static readonly float[] SeatZ={-2.85f,-1.987f,1.923f,2.818f};
    static readonly float Up=Atan2(3.32f,4),Down=-Atan2(Floor,Hinge-Toe);
    static readonly float Main=Sqrt(3.32f*3.32f+16);
    static readonly float Extended=Sqrt(Floor*Floor+(Hinge-Toe)*(Hinge-Toe));
    static readonly float Grade=Floor/(Hinge-Toe);
    internal readonly float[] HingeKeys;
    internal float Ramp {get;private set;}=1;
    internal float Doors {get;private set;}
    internal bool Passage=>Ramp>=.9998f;
    internal bool Stowed=>Ramp<=.0001f;
    internal bool DoorClear=>Doors>=.94f;
    internal int Packs {get;private set;}=255;
    internal bool Lockout {get;private set;}
    internal bool Requested {get;private set;}
    internal int Interlocks {get;private set;}
    internal bool Safety {get;private set;}
    internal float Aperture=>Math.Min(Hatch,Max(0,Doors*1.454f-.088f));
    float clock,slide;

    readonly bool canFit;
    internal bool OpenDeck {get;private set;}
    internal void AdmitDeck(bool complete)=>OpenDeck=canFit&&complete;
    internal bool CanPilot(Vector3 feet,Vector3 facing,bool grounded)=>OpenDeck
        ?Companionway.Invite(feet,facing,grounded)
        :feet.Z>2.735f&&facing.Z>.36f;

    internal Cabin(float[] steps,bool guardAirframe=false)
    {
        if(steps==null||steps.Length!=33||steps[0]!=0||steps[^1]!=1)
            throw new InvalidDataException("Ramp clock");
        for(int i=1;i<steps.Length;i++)if(!float.IsFinite(steps[i])||steps[i]<=steps[i-1])
            throw new InvalidDataException("Ramp pose order");
        canFit=guardAirframe;
        HingeKeys=steps;
        clock=1;
    }

    internal void Refit(){Packs=255;Requested=false;}
    internal static Vector3 Seat(int i)=>new(i>=4?1.953f:-1.953f,Floor+.846f,SeatZ[i%4]);
    internal static Vector3 Exit(int side)=>new(side*Threshold,Floor,0);
    internal void Door()=>Requested=!Requested;
    internal bool Has(int id)=>id>=0 && id<8 && (Packs&(1<<id))!=0;
    internal bool Take(int id)
    {
        if(!Has(id))return false;
        Packs &= ~(1<<id);
        return true;
    }

    internal int NearPack(Vector3 eye,Vector3 forward)
    {
        int best=-1;
        float distance=2.22f;
        for(int i=0;i<8;i++)
        {
            if(!Has(i))continue;
            var to=Seat(i)-eye;
            float span=to.Length();
            if(span>distance||Dot(forward,to)<.42f*span)continue;
            best=i;
            distance=span;
        }
        return best;
    }

    internal void Animate(float dt,bool lower,bool flying,bool tailOccupied,bool hatchOccupied)
    {
        bool block=!lower&&tailOccupied;
        if(block && !Lockout)Interlocks++;
        Lockout=block;
        clock=Math.Clamp(clock+((lower||block)?dt:-dt)/1.442f,0,1);
        float x=clock*(HingeKeys.Length-1);
        int k=Math.Min((int)x,HingeKeys.Length-2);
        Ramp=HingeKeys[k]+(HingeKeys[k+1]-HingeKeys[k])*(x-k);
        if(!flying)Requested=false;
        float demand=flying?(Requested?1:.5f):0;
        Safety=hatchOccupied && demand<1;
        slide=Runner.Approach(slide,Safety?1:demand,dt*1.42f);
        Doors=slide*slide*(3-2*slide);
    }

    internal void Part(int group,out Vector3 point,out Quaternion turn)
    {
        point=Zero;
        turn=Quaternion.Identity;
        if(group==1||group==2)
        {
            point=new(0,Floor,Hinge);
            turn=Quaternion.CreateFromAxisAngle(UnitX,Up+(Down-Up)*Ramp);
            if(group==2)point+=Transform(new Vector3(0,-.05f*(1-Ramp),-Main+.235f+(1-Ramp)*(Extended-Main+.33f)),turn);
        }
        else if(group>=3&&group<=6)point.Z=(group%2==1?-1:1)*Doors*1.454f;
    }

    static float Level(float z)=>Math.Clamp((z-Toe)*Grade,0,Floor);
    internal bool Room(Vector3 p,float radius,float height)
    {
        float x=Abs(p.X),z=p.Z;
        if(!float.IsFinite(x+p.Y+z+height+radius)||z<Toe-1.1f)return false;
        if(z>(OpenDeck?Companionway.Front:FloorEnd)-radius)return OpenDeck&&Companionway.Standing(p,radius,height);
        if(z<Hinge+radius)
        {
            if(z<Hinge+.016f && !Passage)return false;
            return x<=Inside-radius && (z<-7.62f||Max(Level(z),p.Y)+height<=5.56f);
        }
        if(Max(Floor,p.Y)+height>TopBeam)return false;
        if(x<=Inside-radius)return true;
        if(Abs(z)>Hatch-radius||x>Threshold+1.43f)return false;
        if(x<Threshold-radius-.09f)return true;
        return DoorClear && Abs(z)<=Aperture-radius;
    }

    public bool Ground(Vector3 p,out float y)
    {
        if(OpenDeck&&p.Z>FloorEnd)return Companionway.Footing(p,out y);
        y=Level(p.Z);
        // Physics uses full body checks in Sweep. This broad phase also permits
        // walking across the lip after the aircraft has latched to either dock.
        return float.IsFinite(p.LengthSquared()) && p.Z<=FloorEnd&&p.Z>=Toe-1.1f &&
               (p.Z>=Hinge||Passage) && (Abs(p.X)<Inside || (Abs(p.Z)<Hatch && Abs(p.X)<Threshold+1.43f));
    }

    public bool Sweep(Vector3 from,Vector3 to,float height,float width)
    {
        float radius=width/.76f;
        int n=Math.Max(1,(int)Ceiling(Distance(from,to)/.09f));
        for(int i=1;i<=n;i++)
        {
            var p=Lerp(from,to,i/(float)n);
            if(!Room(p,radius,height))return false;
        }
        return true;
    }

    public bool Clearance(Vector3 from,Vector3 to,float height,float radius)=>false;
    public bool Top(Vector3 p,float limit,out float h){h=Floor;return false;}
    public bool Headroom(Vector3 p,float before,float after,float radius)=>Room(p,radius,after);

    // A box intersection is evaluated in one local frame. Parallel rays may
    // start on a wall. A negative normal faces the other end of each slab.
    internal static float Box(Vector3 eye,Vector3 ray,Vector3 lo,Vector3 hi,float radius,float range)
    {
        float t=0,e=range;
        for(int i=0;i<3;i++)
        {
            float pos=i==0?eye.X:i==1?eye.Y:eye.Z,dir=i==0?ray.X:i==1?ray.Y:ray.Z;
            float a=(i==0?lo.X:i==1?lo.Y:lo.Z)-radius-pos;
            float b=(i==0?hi.X:i==1?hi.Y:hi.Z)+radius-pos;
            if(Abs(dir)<.000001f)
            {
                if(a>0||b<0)return range;
                continue;
            }
            a/=dir;b/=dir;
            t=Max(t,Min(a,b));
            e=Min(e,Max(a,b));
            if(t>e)return range;
        }
        return t;
    }

    public float Reach(Vector3 origin,Vector3 direction,float max,float radius)
    {
        float t=max;
        void Test(float x0,float y0,float z0,float x1,float y1,float z1)
        {
            t=Box(origin,direction,new(x0,y0,z0),new(x1,y1,z1),radius,t);
        }
        Test(-2.79f,TopBeam,-7.48f,2.79f,5.94f,4.63f);
        Test(-3.31f,2.19f,Hinge,3.31f,Floor,4.53f);
        if(OpenDeck)t=Companionway.Reach(origin,direction,t,radius);
        else Test(-2.78f,Floor,FloorEnd,2.78f,6.04f,4.43f);
        if(!Passage)Test(-2.61f,Floor-.04f,Hinge-.08f,2.61f,TopBeam,Hinge);
        else if(direction.Y-Grade*direction.Z<-.000001f)
        {
            float s=(origin.Y-radius-(origin.Z-Toe)*Grade)/(Grade*direction.Z-direction.Y);
            var p=origin+direction*s;
            if(s>=0&&s<t&&p.Z<=Hinge&&p.Z>=Toe&&Abs(p.X)<1.93f)t=s;
        }
        for(int s=-1;s<=1;s+=2)
        {
            float a=s<0?-3.34f:Inside,b=s<0?-Inside:3.34f;
            Test(a,2.23f,Hinge,b,TopBeam,-Hatch);
            Test(a,2.23f,Hatch,b,TopBeam,4.33f);
            a=s<0?-3.56f:3.118f;b=s<0?-3.118f:3.56f;
            Test(a,Floor,-Hatch,b,TopBeam,-Aperture);
            Test(a,Floor,Aperture,b,TopBeam,Hatch);
            a=s<0?-2.57f:1.86f;b=s<0?-1.86f:2.57f;
            Test(a,2.32f,-7.47f,b,TopBeam,Hinge);
        }
        return t;
    }
}
