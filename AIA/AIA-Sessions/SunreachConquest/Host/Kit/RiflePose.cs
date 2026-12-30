using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// Fitted to the end rings of the three retained meshes in Barrels03. All
// values are relative to the gun bone, before undoing the inverse bind pose.
internal readonly record struct GunFit(int Joint,Vector3 Tip,Vector3 Axis)
{
    internal static GunFit Read(int count,int spent)=>count switch
    {
        19=>new(17,new(.9642522f,-.4325347f,.6062729f),new(.7935452f,-.3505592f,.4973874f)),
        23=>new(14,new(.1643258f,-.2031577f,.6888473f),new(.2521052f,-.3383747f,.9066121f)),
        33=>new(13,(spent%3) switch
        {
            1=>new(-.0678460f,-.0275832f,.9146460f),
            2=>new(.0781774f,-.0275844f,.9146456f),
            _=>new(.0050141f,.0897475f,.9146468f)
        },UnitZ),
        _=>throw new ArgumentException("Unknown rifle")
    };
    internal Vector3 End(PoseKey[] p)=>p[Joint].Pivot+Transform(Tip,p[Joint].Turn);
    internal Vector3 Front(PoseKey[] p)=>Normalize(Transform(Axis,p[Joint].Turn));
}

// Aim is a modifier on the shooter's original burst. Hip, legs, weapon,
// fingers and wrists retain the donor's relationships. Each bent arm is
// re-solved from its shoulder to its own grip after the barrel is elevated.
internal static partial class RiflePose
{
    static Quaternion Swing(Vector3 a,Vector3 b)
    {
        float dot=Dot(a,b);
        if(dot<-.99998f)
        {
            var spin=Cross(a,Abs(a.Y)<.9f?UnitY:UnitX);
            return Quaternion.CreateFromAxisAngle(Normalize(spin),PI);
        }
        return Quaternion.Normalize(new Quaternion(Cross(a,b),1+dot));
    }
    static PoseKey Turn(in PoseKey p,Quaternion q,Vector3 shift)
        =>new(Transform(p.Pivot,q)+shift,Quaternion.Normalize(q*p.Turn));

    readonly struct Arm
    {
        readonly int upper,lower;
        readonly Vector3 baseJoint,elbow,wrist;
        readonly float upperLength,lowerLength;
        internal Arm(PoseKey[] p,int a,int b,int c)
        {
            upper=a;lower=b;
            baseJoint=p[a].Pivot;elbow=p[b].Pivot;wrist=p[c].Pivot;
            upperLength=Distance(baseJoint,elbow);
            lowerLength=Distance(elbow,wrist);
        }
        internal Vector3 Root=>baseJoint;
        internal Vector3 Limit(Quaternion q,Vector3 shift,Quaternion torso,Vector3 offset)
        {
            var d=Transform(wrist,q)+shift-(Transform(baseJoint,torso)+offset);
            float range=d.Length();
            float r=Math.Clamp(range,Abs(upperLength-lowerLength)+.0025f,upperLength+lowerLength-.003f);
            return range>.00001f?shift+d*((r-range)/range):shift;
        }
        internal void Solve(PoseKey[] p,Quaternion q,Vector3 shift,Quaternion torso,Vector3 offset)
        {
            var a=Transform(baseJoint,torso)+offset;
            var c=Transform(wrist,q)+shift;
            var d=c-a;
            float l=Max(.00001f,d.Length());
            d/=l;
            float f=(upperLength*upperLength-lowerLength*lowerLength+l*l)/ (2*l);
            var line=Normalize(wrist-baseJoint);
            var hint=elbow-baseJoint;
            hint-=line*Dot(line,hint);
            var bend=Transform(Transform(hint,q),Swing(Transform(line,q),d));
            if(bend.LengthSquared()<1e-8f)bend=Cross(d,Abs(d.X)<.9f?UnitX:UnitZ);
            var b=a+d*f+Normalize(bend)*Sqrt(Max(0,upperLength*upperLength-f*f));
            var neutral=Quaternion.Slerp(torso,q,.18f);
            var correction=neutral*Quaternion.Conjugate(q);
            p[upper]=new(p[upper].Pivot,correction*p[upper].Turn);
            Refit(p,upper,a,b-a,elbow-baseJoint,neutral);
            Refit(p,lower,b,c-b,wrist-elbow,q);
        }
        static void Refit(PoseKey[] p,int index,Vector3 pivot,Vector3 current,Vector3 old,Quaternion q)
        {
            var delta=Swing(Transform(Normalize(old),q),Normalize(current));
            p[index]=new(pivot,Quaternion.Normalize(delta*p[index].Turn));
        }
    }

    static int Portion(int n,int i)=>n switch
    {
        19=>i switch {2 or 4 or >=11 and <=16=>0,1 or 18=>1,3=>2,_=>3},
        23=>i switch {<=7=>0,8 or 9 or 11 or 17=>1,10=>2,_=>3},
        33=>i switch {9 or 10 or 21 or 22 or 23 or 27 or 28=>0,
                    0 or 3 or 4 or 15 or 20 or 24 or 25 or 26=>1,18=>2,_=>3},
        _=>0
    };

    internal static void Bear(PoseKey[] p,GunFit fit,Vector3 direction)
    {
        int n=p.Length;
        var high=n==19?new Arm(p,5,7,9):n==23?new Arm(p,12,13,15):new Arm(p,1,11,16);
        var low=n==19?new Arm(p,6,8,10):n==23?new Arm(p,18,19,20):new Arm(p,2,12,17);
        var centre=(high.Root+low.Root)*.5f;
        var waist=p[n==19?2:n==23?8:21].Pivot;
        var side=n==23?1:-1;
        float lift=Math.Clamp(direction.Y,0,1);
        float cheek=n==23?.046f+.084f*lift:n==33?.101f+.139f*lift:.017f;
        var brace=side*cheek*UnitX+lift*(n==23?.065f:n==33?.092f:.021f)*UnitZ;
        var q=Swing(fit.Front(p),Normalize(direction));
        float radians=2*Acos(Math.Clamp(q.W,-1,1));
        var spine=Quaternion.Slerp(Quaternion.Identity,q,Min(.49f,.49f/Max(.00001f,radians)));
        var offset=waist-Transform(waist,spine);
        var shift=Transform(centre,spine)+offset-Transform(centre,q)+brace;
        for(int k=0;k<5;k++)
        {
            shift=high.Limit(q,shift,spine,offset);
            shift=low.Limit(q,shift,spine,offset);
        }
        var head=Quaternion.Slerp(spine,q,.60f);
        var neck=offset-side*UnitX*cheek*.185f;
        if(n==33)
        {
            // Duck to the inboard side of the linked barrels on a steep shot.
            float highAngle=lift*lift*lift;
            neck+=highAngle*new Vector3(.084f,0,-.079f);
        }
        for(int i=0;i<n;i++)
        {
            int part=Portion(n,i);
            if(part==0)continue;
            if(part==1)p[i]=Turn(p[i],spine,offset);
            else if(part==2)p[i]=new(Transform(p[i].Pivot,spine)+neck,Quaternion.Normalize(head*p[i].Turn));
            else p[i]=Turn(p[i],q,shift);
        }
        // Correct the swung joint orientations, with the hands already
        // carried as one rigid unit with the gun.
        high.Solve(p,q,shift,spine,offset);
        low.Solve(p,q,shift,spine,offset);
        p[n==19?0:n==23?22:19]=new(fit.End(p),p[fit.Joint].Turn);
    }
}
