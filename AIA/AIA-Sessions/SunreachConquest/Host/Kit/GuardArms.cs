using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// The 81-slot rifle family only. Bind-space wrist pivots are per mesh.
// All transforms map source metres to the local presentation frame.
internal sealed class GuardArms
{
    readonly Vector3[] rest;
    internal readonly Link[] Pose=new Link[81];
    internal const float BodyScale=.956f,GunScale=.832f;
    internal GuardArms(Vector3[] pivots)
    {
        if(pivots.Length!=81 || Distance(pivots[25],new(.33f,1.254f,.489f))>.002f)
            throw new ArgumentException("Rifle bind");
        rest=(Vector3[])pivots.Clone();
        for(int i=0;i<81;i++)rest[i]*=i==25?GunScale:BodyScale;
    }
    static Quaternion Rotate(Vector3 a,Vector3 b)
    {
        a=Normalize(a);b=Normalize(b);
        if(Dot(a,b)<-.9999f)return Quaternion.CreateFromAxisAngle(Normalize(Cross(a,Math.Abs(a.Y)<.9f?UnitY:UnitX)),MathF.PI);
        return Quaternion.Normalize(new Quaternion(Cross(a,b),1+Dot(a,b)));
    }
    internal void Fit(Link gun,bool plasma,bool launcher)
    {
        Array.Fill(Pose,Link.Neutral);
        Pose[25]=Link.Place(rest[25],gun.Shift,gun.Turn);
        Side(true,gun,plasma,launcher);
        Side(false,gun,plasma,launcher);
    }
    void Side(bool right,Link gun,bool plasma,bool launcher)
    {
        int s=right?22:47,e=s+1,h=e+1;
        int sign=right?1:-1;
        var offset=right?new Vector3(.051f,-.012f,plasma?-.072f:-.066f):
            launcher?new(-.068f,-.038f,.182f):ShoulderGrip.Fore(plasma?Weapon.Plasma:Weapon.Lasgun);
        var wrist=gun.Apply(offset);
        var palm=gun.Turn*(right?Quaternion.CreateFromYawPitchRoll(-.112f,-1.285f,.025f):ShoulderGrip.Cradle);
        float a=Distance(rest[s],rest[e]),b=Distance(rest[e],rest[h]);
        var line=Normalize(wrist-rest[s]);
        float d=Math.Clamp(Distance(wrist,rest[s]),Math.Abs(a-b)+.001f,a+b-.001f);
        var start=wrist-line*d;
        var pole=new Vector3(.43f*sign,-1,-.35f);
        var axis=pole-line*Dot(pole,line);
        if(axis.LengthSquared()<.00001f)axis=Cross(line,UnitX);
        float x=(a*a-b*b+d*d)/(2*d);
        var mid=start+line*x+Normalize(axis)*MathF.Sqrt(Math.Max(0,a*a-x*x));
        var upper=Pose[s]=Link.Place(rest[s],start,Rotate(rest[e]-rest[s],mid-start));
        var lower=Pose[e]=Link.Place(rest[e],mid,Rotate(rest[h]-rest[e],wrist-mid));
        Pose[h]=Pose[h+2]=Link.Place(rest[h],wrist,palm);
        Pose[h+18]=lower;Pose[h+19]=Pose[h];Pose[h+20]=Pose[h+21]=upper;
        for(int digit=0;digit<5;digit++)
        {
            var parent=Pose[h];
            for(int j=0;j<3;j++)
            {
                int i=h+3+digit*3+j;
                float angle=digit==3?(j==0?.84f:.24f):digit==4 && right?.24f:j==0?.7f:.63f;
                var q=Quaternion.CreateFromAxisAngle(UnitZ,-sign*angle);
                if(digit==3 && j==0)q*=Quaternion.CreateFromAxisAngle(UnitX,right?1.02f:.52f);
                parent=Pose[i]=Link.Place(rest[i],parent.Apply(rest[i]),parent.Turn*q);
            }
        }
    }
}
