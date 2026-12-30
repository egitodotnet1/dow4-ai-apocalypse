using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

internal sealed partial class Sand
{
    internal string BankNote {get;private set;}
    bool DenyBank(string cause){BankNote=cause;return false;}
    const float BankLimit=6.28f;
    internal int Stages=>Strike.Breach?12:Pulses;
    internal float MaxCut=>Strike.Breach?BankLimit:3.2f;
    internal float MaxBank=>Strike.Breach?BankLimit:1.29f;

    // When a low embankment interrupts the line, material from the upper
    // shoulder can form a traversable apron along the line of fire. Require
    // full support at both ends and a continuous, dry strip on both sides.
    // A lava edge, ravine or protected footing cannot become a causeway.
    bool Bank(in RailShot shot,Vector3 forward,Vector3 entry)
    {
        BankNote=null;
        var target=shot.Impact;
        var side=new Vector3(forward.Z,0,-forward.X);
        float H(float t,float s)
        {
            var q=target+forward*t+side*s;
            return Terrain(q.X,q.Z);
        }
        float toe=H(3,0),crest=H(77,0);
        float rise=crest-toe;
        if(!(rise>=5.2f&&rise<=15.65f))return false;
        for(int k=-12;k<=12;k+=4)
        for(int along=-17;along<=0;along+=2)
            if(Abs(H(along,k)-toe)>1.92f||Abs(H(95+along,k)-crest)>1.92f)return DenyBank("Approach");
        float start=0,grade=0;
        for(int step=1;step<=82;step++)
        {
            float a=H(step,0),b=H(step-1,0);
            if(a<toe-1.3f||a>crest+1.3f||a-b<-.69f)return DenyBank("Irregular");
            if(a-b>grade)grade=a-b;
            if(a>=toe+rise*.5f&&start==0)start=step-1+(toe+rise*.5f-b)/Max(a-b,.0001f);
        }
        if(start<30||start>47||grade<.552f||grade>2.23f||Dot(entry-target,forward)>start+1)return DenyBank("Location");
        float half=Min(34,start-2),apron=Min(25,half-4);
        float run=start-half,end=start+half;
        float maxGrade=rise/(2*half-apron);
        if(maxGrade>.422f||end>82)return false;
        float centreAt=Min(start+9,50);
        var centre=target+centreAt*forward;
        centre.Y=H(centreAt,0);
        var pit=new Pit(last,centre,forward,3.18f);
        for(int sign=-1;sign<=1;sign+=2)
        {
            for(int x=0;x<=20;x+=4)
            {
                float baseY=H(run,sign*x),upper=H(end,sign*x);
                if(Abs(baseY-toe)>1.8f||Abs(upper-crest)>1.8f)return false;
                float prev=baseY;
                for(int step=2;step<=2*half;step+=2)
                {
                    float elevation=H(run+step,sign*x);
                    if(elevation<toe-1.87f||elevation>crest+1.87f||
                       elevation-prev<-1.44f||elevation-prev>4.46f)return DenyBank("Flank");
                    prev=elevation;
                }
            }
        }
        for(int i=0;i<Excavations;i++)
        {
            var d=scars[i].Centre-centre;
            if(d.X*d.X+d.Z*d.Z<89*89)return false;
        }
        if(Allowed!=null&&!Allowed(pit))return false;
        int n=29;
        int x0=(int)Round((target.X+start*forward.X)/Spacing)+281-n/2;
        int z0=278-(int)Round((target.Z+start*forward.Z)/Spacing)-n/2;
        if(x0<2||z0<2||x0+n>Grid-2||z0+n>Grid-2)return false;
        // Ease onto and off the incline. Changes in longitudinal grade are
        // spread over several cells so a long chassis keeps its end rollers.
        float up=0,down=0,deepest=0;
        int columns=0;
        for(int i=0;i<n;i++)
        for(int j=0;j<n;j++)
        {
            int ix=x0+i,iz=z0+j,cell=i*n+j;
            float x=XAt(ix),z=ZAt(iz),h=SampleAt(ix,iz);
            original[cell]=settled[cell]=h;
            var at=new Vector3(x,h,z);
            float t=Dot(at-target,forward),u=Dot(at-target,side);
            if(t<3||t>=end+6||Abs(u)>=33)continue;
            if(Abs(h-OriginalAt(ix,iz))>.0001f||!FreeDeposit(x,z)||Molten(at)||h<-49||
                Walls.Trace(at+UnitY*12,-UnitY,22,3.96f)<21.999f)return DenyBank("Obstacle");
            if(t<run-4||t>end+4)continue;
            float a=Math.Clamp(t-run,0,2*half);
            float level=a<apron?maxGrade*.5f*a*a/apron:
               a>2*half-apron?rise-maxGrade*.5f*(2*half-a)*(2*half-a)/apron:
               maxGrade*(a-apron*.5f);
            float offset=Ease(3,run+9,t)*(1-Ease(end-8,end+4,t))*(1-Ease(14,33,Abs(u)));
            // The displaced shoulder is lower than an infantry step and
            // outside the approach used by the two broadest track assemblies.
            float spoil=.34f*Ease(12,18,Abs(u))*(1-Ease(18,27,Abs(u)))*Ease(5,start,t)*(1-Ease(start,end,t));
            float d=(toe+level-h)*offset+spoil;
            if(Abs(d)<.002f)continue;
            if(!float.IsFinite(d)||Abs(d)>BankLimit||i*j==0||i>=n-1||j>=n-1)return DenyBank("Depth");
            if(d>0)up+=d;
            else {down-=d;deepest=Max(deepest,-d);}
            settled[cell]=h+d;
            columns++;
        }
        if(columns<24||deepest<1.16f||up<down*.26f||down<up*.58f)return DenyBank("Balance");
        X0=x0;Z0=z0;Span=n;
        Current=pit with{Depth=deepest};
        Strike=new(last,target,entry,centre,forward,centreAt,Pit.Length,Pit.Width,deepest,true){Breach=true};
        Furrow=Worn=0;
        for(int k=3;k<=end;k++)
        {
            var v=target+forward*k;
            if(Displacement(v.X,v.Z)>-.05f)continue;
            Furrow=k;
            Worn++;
        }
        return true;
    }
}
