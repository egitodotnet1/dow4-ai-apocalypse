using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// Inertial ball and lever frame are presented in the aircraft basis. No
// dependency on the rendering camera, aim, free look, HUD or input sampling.
internal readonly record struct DeckSignal(Quaternion Body,float Power,float Lift,float Speed,float Altitude,bool Parked,float Vertical=0);

internal sealed class DeckGyro
{
    internal const int Ball=0,LeftFeed=1,Climb=2,Port=3,Starboard=4,CyclicLeft=5,CyclicRight=6,Drums=7,Count=14;
    internal static readonly Vector3 Dome=new(1,1,.153f);
    internal readonly HelmLink[] Links=new HelmLink[Count];
    internal Quaternion Velocity {get;private set;}
    internal Quaternion Height {get;private set;}
    internal Vector3 LocalUp {get;private set;}
    internal bool Parked {get;private set;}
    const float Angle=PI/180;
    static Quaternion Turn(float x,float top,float span)
        =>Quaternion.CreateFromAxisAngle(UnitZ,(.5f-Math.Clamp(x/top,0f,1f))*span*Angle);
    static readonly Quaternion[] Figures=Wheel();
    static Quaternion[] Wheel()
    {
        var values=new Quaternion[10];
        for(int i=0;i<values.Length;i++)values[i]=Quaternion.CreateFromAxisAngle(UnitY,i*2*PI/10);
        return values;
    }
    void Counter(float value,bool right)
    {
        int places=right?4:3,first=right?Drums+3:Drums;
        float centre=right?.356f:-.356f;
        int n=(int)Math.Clamp(value+.5f,0,right?9999:999);
        for(int i=places-1;i>=0;--i)
        {
            Links[first+i]=new(new(centre+(i-.5f*(places-1))*.036f,5.276f,9.7777f),Figures[n%10]);
            n/=10;
        }
    }
    internal bool Update(in DeckSignal s,SeatMotion pilot=null)
    {
        if(!(Abs(s.Body.LengthSquared()-1)<.005f)||!float.IsFinite(s.Speed+s.Power+s.Altitude+s.Vertical+s.Lift))
            return false;
        var a=Quaternion.Normalize(s.Body);
        // Camera looks along +Z while the visible hemisphere faces -Z.
        // Reflect the inverse basis about the instrument face. No Euler
        // conversion or discontinuity through vertical or inverted flight.
        var ball=new Quaternion(a.X,a.Y,-a.Z,a.W);
        Links[Ball]=new(new(0,5.094f,9.79765f),ball);
        LocalUp=Transform(UnitY,Quaternion.Conjugate(a));
        Velocity=Turn(s.Speed,80,270);
        Height=Turn(s.Altitude,320,270);
        Parked=s.Parked;
        Counter(s.Speed,false);Counter(s.Altitude,true);
        for(int j=0;j<2;j++)
        {
            int side=j*2-1;
            // Bottom right covers both hover and high-speed flight. Zero
            // is straight up. Descent moves the pointer counterclockwise.
            var lower=j==0?Turn(s.Lift,1,266):Quaternion.CreateFromAxisAngle(UnitZ,
                -133*Angle*Asinh(Math.Clamp(s.Vertical,-80f,80f)*.25f)/Asinh(20f));
            Links[LeftFeed+j]=new(new(.646f*side,4.978f,9.7956f),lower);
            // The two aft repeaters share the same measured engine power.
            var axis=Quaternion.CreateFromAxisAngle(UnitY,side*25*Angle);
            Vector3 origin=new(.912f*side,4.802f,5.612f);
            Links[Port+j]=new(origin+Transform(new(0,.112f,-.029f),axis),axis*Turn(s.Power,1,266));
            Links[CyclicLeft+j]=pilot==null?new(Zero,Quaternion.Identity):pilot.Controls[j];
        }
        return true;
    }
}
