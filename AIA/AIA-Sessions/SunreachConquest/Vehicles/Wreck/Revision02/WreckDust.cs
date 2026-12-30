using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Breakup;

namespace Princeps.Transit;

// Secondary venting and kicked-up ground material only. The host owns the
// primary strike, report and damage. Cards share the existing Strike.fx table.
internal sealed class WreckDust
{
    internal readonly record struct Card(int Tile,Vector3 Centre,Vector3 Width,Vector3 Height,float Depth);
    internal readonly Card[] Hot=new Card[36],Cold=new Card[34];
    internal int Lights {get;private set;}
    internal int Plumes {get;private set;}
    Vector3 right,up,eye,forward;
    static int Page(int n,int size,float age)=>n+Math.Clamp((int)(size*age),0,size-1);
    internal void Draw(Breakup source,Vector3 origin,Quaternion angle)
    {
        Lights=Plumes=0;
        if(!source.Active)return;
        float age=source.Age;
        eye=origin;
        forward=Transform(UnitZ,angle);
        up=Transform(UnitY,angle);
        right=Transform(UnitX,angle);
        uint seed=source.Seed;
        if(age>3.25f)return;
        // Directional spall from the contact and then the far skin. Secondary
        // flashes follow visible metal and leave the excavated centre open.
        var travel=source.Direction;
        var cross=source.SpinAxis;
        var high=Cross(travel,cross);
        for(int i=0;i<26;i++)
        {
            float a=Tau*Next(ref seed);
            float speed=95+113*Next(ref seed);
            float duration=.175f+.57f*Next(ref seed);
            float delay=.003f+.052f*Next(ref seed);
            float twist=.046f+.338f*Next(ref seed);
            float t=age-delay;
            if(t<=0||t>=duration)continue;
            var normal=Normalize(travel+twist*(cross*Cos(a)+high*Sin(a)));
            normal.Y=Abs(normal.Y+.104f)*.61f+.065f;
            float k=Exp(-t*1.34f);
            var point=source.Hit+travel*2+normal*(speed*(1-k)/1.34f)-UnitY*(Gravity*.5f*t*t);
            var v=normal*(speed*k)-UnitY*(Gravity*t);
            float fade=Min(1,4*(1-t/duration));
            var side=Cross(v,eye-point);
            if(side.LengthSquared()>.00001f)
                Add(true,13,point,Normalize(side)*(.072f*fade),v*(.023f*fade));
        }
        var centre=source.Hull;
        var downrange=Normalize(new Vector3(travel.X,0,travel.Z)+UnitZ*.00001f);
        for(int i=0;i<5;i++)
        {
            float t=(age-i*.041f)/(.73f+i*.065f);
            if(t<0||t>=1)continue;
            float radius=(i==0?7.3f:i==1?5.7f:4.45f)*(.76f+.69f*t);
            float path=(i==0?3.8f:1.4f+i*1.97f)+(26.3f-3.91f*i)*(1-Exp(-4.67f*t));
            var mid=Lerp(source.Hit,centre,.4f)+downrange*path+cross*(i<2?0:(i%2==1?-3.1f:2.94f))+
                    UnitY*(.35f+t*6.42f);
            var flank=downrange-forward*Dot(downrange,forward);
            var r=flank.Length();
            var axis=r>.03f?flank/r:right;
            Add(true,Page(79,42,t),mid,axis*radius*(1+.9f*r),Cross(forward,axis)*(radius*.88f));
        }
        for(int i=0;i<8;i++)
        {
            float t=(age-.013f-.008f*i)/(1.05f+.13f*(i%4));
            if(t<0||t>=1)continue;
            float a=Tau*i/8;
            var edge=new Vector3(Cos(a),0,Sin(a));
            var point=source.Origin+edge*(3.41f+6.66f*t)+downrange*((1-Exp(-5*t))*(8.1f+1.88f*i))+UnitY*(1.19f+2.26f*t);
            float w=3.71f+4.69f*t;
            Add(false,Page(17,31,t),point,right*w,up*(w*.52f));
        }
        // Only large individual plates vent. Their starting points and heights
        // come from this event's own rigid-body paths.
        int ordinal=0;
        for(int j=Count+1;j<source.Total;j+=4,ordinal++)
        {
            if(!source.Draw[j])continue;
            var point=source.Centre(j);
            var launch=source.Start(j);
            float h=age-.022f*ordinal;
            if(h<=0||h>=2.89f)continue;
            if(h<.73f&&ordinal%2==0)
            {
                float w=1.53f*(1-.67f*h);
                Add(true,Page(79,42,h/.73f),point,right*w,up*w);
            }
            for(int k=0;k<3;k++)
            {
                float t=(h-.064f*k)/(1.55f+ordinal*.133f);
                if(t<=0||t>=1)continue;
                var mist=Lerp(launch,point,.96f-.115f*k)+UnitY*(.37f+t*4.89f)+cross*(1.93f*t);
                float w=1.21f+3.6f*t;
                var streak=point-launch;
                var flat=streak-forward*Dot(streak,forward);
                var pivot=flat.LengthSquared()>.01f?Normalize(flat):right;
                Add(false,Page(48,31,t),mist,pivot*(w+flat.Length()*.091f),Cross(forward,pivot)*(w*.75f));
            }
        }
    }
    void Add(bool hot,int tile,Vector3 centre,Vector3 wide,Vector3 height)
    {
        float depth=Dot(centre-eye,forward);
        if(depth<.46f||depth>Breakup.Range+32)return;
        float radius=Max(wide.Length(),height.Length());
        float shrink=Min(1,depth*.39f/Max(.001f,radius));
        var card=new Card(tile,centre,wide*shrink,height*shrink,depth);
        if(hot){Hot[Lights++]=card;return;}
        int j=Plumes++;
        while(j>0&&Cold[j-1].Depth<depth){Cold[j]=Cold[j-1];--j;}
        Cold[j]=card;
    }
}
