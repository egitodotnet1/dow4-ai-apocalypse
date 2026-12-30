using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static Princeps.Field.KitService;

namespace Princeps.Field;

// Absolute skin transforms from the donor's bind space. All 46 original
// indices stay in their authored order, including the paired finger chains.
public sealed partial class OriginPose
{
    readonly Vector3[] rest;
    public readonly Link[] Bones=new Link[46];
    public float LeftGap,RightGap,LeftReach,RightReach;
    public OriginPose(OriginArt a)
    {
        rest=a.Rest;
        Array.Fill(Bones,Link.Neutral);
    }
    static Quaternion Turn(Vector3 a,Vector3 b)
    {
        a=Normalize(a);b=Normalize(b);
        float d=Math.Clamp(Dot(a,b),-1,1);
        if(d<-.9999f)return Quaternion.CreateFromAxisAngle(
            Normalize(Cross(a,MathF.Abs(a.X)<.85f?UnitX:UnitY)),MathF.PI);
        return Quaternion.Normalize(new Quaternion(Cross(a,b),1+d));
    }
    static Vector3 Bend(Vector3 basePoint,Vector3 end,Vector3 pole,float a,float b)
    {
        var d=end-basePoint;
        float h=Math.Max(.0001f,d.Length());
        var line=d/h;
        var axis=pole-line*Dot(line,pole);
        if(axis.LengthSquared()<.0001f)axis=Cross(line,MathF.Abs(line.X)<.85f?UnitX:UnitY);
        float x=Math.Clamp((a*a-b*b+h*h)/(.000001f+2*h),0,a);
        return basePoint+x*line+MathF.Sqrt(Math.Max(0,a*a-x*x))*Normalize(axis);
    }
    Link Segment(int first,int end,Vector3 a,Vector3 b)=>
        Link.Place(rest[first],a,Turn(rest[end]-rest[first],b-a));

    void Leg(Suit suit,bool right)
    {
        int hip=right?38:17,knee=right?40:19,foot=right?39:18,ankle=right?24:3,toe=right?41:20;
        int heel=right?111:122;
        var movement=suit.Pose[heel];
        var stance=suit.Source.Pivot[heel];
        var at=rest[foot]+movement.Apply(stance)-stance;
        at.X+=(right?-1:1)*.031f;
        var root=Bones[22].Apply(rest[hip]);
        var reach=at-root;
        float first=Distance(rest[knee],rest[hip]),second=Distance(rest[foot],rest[knee]);
        if(reach.Length()>first+second-.0002f)at=root+Normalize(reach)*(first+second-.0002f);
        var bend=Bend(root,at,new(right?.11f:-.11f,0,1),first,second);
        Bones[hip]=Segment(hip,knee,root,bend);
        Bones[knee]=Bones[ankle]=Segment(knee,foot,bend,at);
        Bones[foot]=Bones[toe]=Link.Place(rest[foot],at,movement.Turn);
        Bones[right?23:2]=Link.Mix(Bones[hip],Bones[22],.62f);
    }

    void Arm(bool right,Link wrist,float fold,float finger,float thumb)
    {
        int s=right?37:16,e=right?27:6,h=right?29:8;
        float sign=right?1:-1;
        var shoulder=Bones[44].Apply(rest[s]);
        var delta=wrist.Shift-shoulder;
        float first=Distance(rest[s],rest[e]),second=Distance(rest[h],rest[e]);
        float distance=delta.Length(),length=first+second;
        float gap=Math.Max(0,distance-(length-.004f));
        // The shoulder rolls forward with the off hand, especially during
        // the slide release. Keep the forearm connected to the held object.
        if(gap>0)shoulder+=delta*(gap/distance);
        var elbow=Bend(shoulder,wrist.Shift,new(sign*.43f,-.97f,-.41f),first,second);
        var upper=Bones[s]=Segment(s,e,shoulder,elbow);
        var lower=Bones[e]=Segment(e,h,elbow,wrist.Shift);
        Bones[right?36:15]=upper;
        Bones[right?25:4]=Bones[44];
        int clavicle=right?26:5;
        Bones[clavicle]=Segment(clavicle,s,Bones[44].Apply(rest[clavicle]),shoulder);
        var hand=Bones[h]=Link.Place(rest[h],wrist.Shift,wrist.Turn);
        var turn=Quaternion.Slerp(lower.Turn,wrist.Turn,.42f);
        Bones[e+1]=Link.Place(rest[e+1],lower.Apply(rest[e+1]),turn);
        void Digit(int i,float curl,float last)
        {
            var baseTurn=Quaternion.CreateFromAxisAngle(UnitZ,-sign*curl);
            var start=Bones[i]=Link.Place(rest[i],hand.Apply(rest[i]),wrist.Turn*baseTurn);
            Bones[i+1]=Link.Place(rest[i+1],start.Apply(rest[i+1]),
                start.Turn*Quaternion.CreateFromAxisAngle(UnitZ,-sign*last));
        }
        Digit(h+1,finger,.83f*finger);
        Digit(h+3,fold,1.06f*fold);
        Digit(h+5,-thumb*.45f,-thumb*.75f);
        if(right){RightGap=gap;RightReach=distance;}
        else {LeftGap=gap;LeftReach=distance;}
    }

    public void Animate(Runner r,Suit suit)
    {
        var native=suit.Pose;
        Bones[22]=native[105];
        Bones[42]=native[1];
        Bones[43]=native[2];
        Bones[44]=native[3];
        Bones[45]=Link.Mix(Bones[42],Bones[43],.57f);
        Bones[21]=Link.Mix(Bones[44],native[5],.45f);
        Bones[0]=Bones[1]=native[5];
        Leg(suit,false);
        Leg(suit,true);
        Hands(r);
    }
}
