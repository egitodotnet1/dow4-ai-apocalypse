using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Transit;

// Optional presentation for a selected real occupant. No input acquisition,
// camera displacement, flight update, ammunition or character writes.
internal enum HelmCrew { Section, Regular, Native }

internal readonly record struct HelmInput(float Pitch,float Roll,float Yaw,float Collective,
    float LookRight,float LookUp,float Load,float Side,bool Steady=false);

internal readonly record struct HelmLink(Vector3 Offset,Quaternion Rotation)
{
    internal Vector3 Apply(Vector3 v)=>Offset+Transform(v,Rotation);
    internal static HelmLink At(Vector3 old,Vector3 now,Quaternion q)=>new(now-Transform(old,q),q);
}

internal sealed class SeatMotion
{
    static readonly Quaternion Id=Quaternion.Identity;
    internal readonly HelmLink[] Links;
    internal readonly Vector3[] Rest;
    internal readonly float Scale;
    internal readonly HelmCrew Family;
    internal Vector3 Pedal(int j)=>new(0,!native&&!cadian&&j==0?.004f:0,((j==0?-1:1)*yaw*.027f)+(native?.019f:cadian?.102f:-.095f));
    internal float Limit {get;private set;}
    internal readonly HelmLink[] Controls=new HelmLink[2];
    internal readonly Vector3[] Wrist=new Vector3[2],Elbow=new Vector3[2],Knees=new Vector3[2],Ankles=new Vector3[2];
    internal Vector3 Eye {get;private set;}
    readonly bool native,cadian;
    readonly int head,spine,pelvis;
    readonly int[] groups;
    readonly Vector3 root;
    readonly Limb[] sides=new Limb[2];
    const int Base=0,Chest=1,Head=2,Stow=3,Thigh=4,Calf=5,Boot=6,Upper=7,Lower=8,Palm=9,Plate=10,Cape=11,Hem=23;
    const int Mirror=12;
    readonly record struct Limb(int Shoulder,int Elbow,int Hand,int Hip,int Knee,int Heel);
    readonly HelmLink[] parts=new HelmLink[24];
    float roll,pitch,yaw,power,g,lateral,turn,nod;
    bool begun;
    internal static Vector3 Pivot(int side)=>new(side*.352f,4.445f,9.634f);
    internal static Vector3 Neutral(int side)=>new(side*.350f,5.072f,9.426f);
    internal bool Equipment(int k)=>groups[k]==Stow;
    internal bool Hood(int k)=>groups[k]==Head;
    static void Need(bool ok,string msg){if(!ok)throw new ArgumentException(msg);}
    public SeatMotion(HelmCrew kind,Vector3[] bind,string[] labels=null)
    {
        int n=bind.Length;
        Family=kind;
        native=kind==HelmCrew.Native;
        cadian=kind==HelmCrew.Regular;
        Need(native?(n is 73 or 81 or 130)&&labels?.Length==n:cadian?n==23:n==19,"Unknown pilot");
        Scale=native?.956f:1;
        Rest=new Vector3[n];groups=new int[n];
        Links=new HelmLink[n];
        for(int i=0;i<n;i++)
        {
            Need(bind[i].LengthSquared()<32,"Joint extent");
            Rest[i]=Scale*bind[i];
        }
        int Key(string label)
        {
            int q=Array.IndexOf(labels,label);
            Need(q>=0,"Missing pilot bone "+label);
            return q;
        }
        if(native)
        {
            head=Key("head_JNT");pelvis=Key("Hip_JNT");spine=Key("spline01_JNT");
            for(int j=0;j<2;j++)
            {
                string s=j==0?"L_":"R_";
                sides[j]=new(Key(s+"arm_JNT"),Key(s+"elbow_JNT"),Key(s+"hand_JNT"),
                    Key(s+"leg_JNT"),Key(s+"knee_JNT"),Key(s+"ankle_JNT"));
            }
            for(int i=0;i<n;i++)groups[i]=NativePart(labels[i]);
            root=Rest[pelvis];
        }
        else if(cadian)
        {
            head=10;spine=8;pelvis=1;root=Rest[1];
            sides[0]=new(18,19,20,2,3,4);
            sides[1]=new(12,13,15,5,6,7);
            groups=new int[]{Base,Base,Thigh,Calf,Boot,Thigh+Mirror,Calf+Mirror,Boot+Mirror,
                  Chest,Chest,Head,Chest,Upper+Mirror,Lower+Mirror,Stow,Palm+Mirror,Palm+Mirror,
                  Chest,Upper,Lower,Palm,Palm,Stow};
        }
        else
        {
            head=3;spine=2;pelvis=4;root=Rest[4];
            sides[0]=new(6,8,10,12,14,16);
            sides[1]=new(5,7,9,11,13,15);
            groups=new int[]{Stow,Chest,Chest,Head,Base,Upper+Mirror,Upper,Lower+Mirror,Lower,
                Palm+Mirror,Palm,Thigh+Mirror,Thigh,Calf+Mirror,Calf,Boot+Mirror,Boot,Stow,Stow};
        }
        Need(Rest[head].Y>1.4f&&Rest[head].Y<1.9f&&root.Y>.79f&&root.Y<1.11f,"Unregistered stature");
        foreach(var s in sides)
        {
            float forearm=Distance(Rest[s.Elbow],Rest[s.Hand]);
            float upper=Distance(Rest[s.Shoulder],Rest[s.Elbow]);
            Need(upper>.2f&&upper<.43f&&forearm>.17f&&forearm<.41f,"Unknown pilot arm");
        }
    }
    static int NativePart(string label)
    {
        if(label.StartsWith("att_",StringComparison.Ordinal)||label.StartsWith("flamerCable",StringComparison.Ordinal)
           ||label.StartsWith("powersword",StringComparison.Ordinal))return Stow;
        if(label.StartsWith("skirt_",StringComparison.Ordinal))
            return label.Contains("cv_03")||label.Contains("_05_cv_02")?Hem:Cape;
        if(label.StartsWith("spline",StringComparison.Ordinal)||label.StartsWith("shoulder_bag",StringComparison.Ordinal))return Chest;
        if(label.Contains("head")||label.Contains("neck")||label.Contains("eye")||label.Contains("jaw")||
           label.Contains("teeth"))return Head;
        if(!label.StartsWith("R_",StringComparison.Ordinal)&&!label.StartsWith("L_",StringComparison.Ordinal))return Base;
        int side=label[0]=='R'?Mirror:0;
        if(label.Contains("leg")||label.Contains("kneecap"))return Thigh+side;
        if(label.Contains("knee"))return Calf+side;
        if(label.Contains("ankle")||label.Contains("toe"))return Boot+side;
        if(label.Contains("shoulderplate"))return Plate+side;
        if(label.Contains("shoulderTwist")||label.Contains("_arm"))return Upper+side;
        if(label.Contains("shoulder"))return Chest;
        if(label.Contains("forearmTwist")||label.Contains("elbow"))return Lower+side;
        return Palm+side;
    }
    static Quaternion X(float a)=>Quaternion.CreateFromAxisAngle(UnitX,a);
    static Quaternion Y(float a)=>Quaternion.CreateFromAxisAngle(UnitY,a);
    static Quaternion Z(float a)=>Quaternion.CreateFromAxisAngle(UnitZ,a);
    internal static Quaternion Align(Vector3 from,Vector3 to)
    {
        from=Normalize(from);to=Normalize(to);
        float q=Dot(from,to);
        if(q<-.99996f)return Quaternion.CreateFromAxisAngle(Normalize(Cross(from,Abs(from.X)<.9f?UnitX:UnitZ)),PI);
        return Quaternion.Normalize(new Quaternion(Cross(from,to),1+q));
    }
    static Vector3 Join(Vector3 a,Vector3 b,Vector3 pole,float l,float r,out float excess)
    {
        var d=b-a;
        float m=Max(.001f,d.Length());
        d/=m;
        float range=Math.Clamp(m,Abs(l-r)+.00008f,r+l-.00008f);
        excess=Abs(m-range);
        float x=(l*l-r*r+range*range)*.5f/range;
        var axis=pole-Dot(pole,d)*d;
        if(axis.LengthSquared()<.0001f)axis=Cross(d,UnitX);
        return a+d*x+Normalize(axis)*Sqrt(Max(0,l*l-x*x));
    }
    internal void Clear(){begun=false;pitch=roll=yaw=power=g=lateral=turn=nod=0;}
    internal bool Step(in HelmInput input,float dt)
    {
        if(!(dt>=0&&dt<=.25f)||!float.IsFinite(input.Pitch+input.Roll+input.Yaw+input.Collective+
              input.LookRight+input.LookUp+input.Load+input.Side))
        {Clear();return false;}
        if(begun&&dt==0)return Limit<.03f;
        float a=begun?1-Exp(-dt*22):1,b=begun?1-Exp(-dt*11):1;
        static float N(float v)=>Math.Clamp(v,-1,1);
        pitch+=a*(N(input.Pitch)-pitch);
        roll+=a*(N(input.Roll)-roll);
        yaw+=a*(N(input.Yaw)-yaw);
        power+=a*(N(input.Collective)-power);
        turn+=a*(N(input.LookRight/1.65f)-turn);
        nod+=a*(N(input.LookUp/1.27f)-nod);
        g+=b*((input.Steady?0:N((input.Load-1)/6))-g);
        lateral+=b*((input.Steady?0:N(input.Side))-lateral);
        Limit=0;
        var origin=native?new Vector3(0,4.855f,8.991f):cadian?new(0,4.845f,8.993f):new(0,4.815f,8.967f);
        var basis=native||cadian?Id:Y(.604f);
        var baseLink=parts[Base]=HelmLink.At(root,origin,basis);
        var lean=X((native?.148f:cadian?.217f:.158f)+g*.018f)*Z(lateral*.024f);
        var spineBase=Rest[spine];
        var jacket=parts[Chest]=HelmLink.At(spineBase,baseLink.Apply(spineBase),lean*basis);
        var neck=Rest[head];
        var look=Y(1.15f*turn)*X(-.62f*nod);
        var helmet=parts[Head]=HelmLink.At(neck,jacket.Apply(neck),look*X(.028f));
        Eye=helmet.Apply(neck+new Vector3(0,native?.062f:cadian?.126f:.116f,native?.105f:.12f));
        parts[Stow]=new(origin,Id);
        var skirt=parts[Cape]=HelmLink.At(root,origin+UnitY*.018f,X(-1.591f));
        Vector3 hinge=root-UnitY*.491f;
        parts[Hem]=HelmLink.At(hinge,skirt.Apply(hinge),X(-.329f));
        for(int i=0;i<2;i++)
        {
            int j=i*Mirror,s=i*2-1;
            var limb=sides[i];
            var A=Rest[limb.Hip];var B=Rest[limb.Knee];var C=Rest[limb.Heel];
            Vector3 p=baseLink.Apply(A);
            Vector3 heel=Ankles[i]=new Vector3(.162f*s,native?4.524f:cadian?4.515f:4.557f,
               (native?9.652f:cadian?9.685f:9.546f)+yaw*s*.027f);
            var knee=Knees[i]=Join(p,heel,new Vector3(.031f*s,1,.26f),Distance(A,B),Distance(B,C),out float reach);
            Limit=Max(Limit,reach);
            parts[Thigh+j]=HelmLink.At(A,p,Align(Transform(B-A,basis),knee-p)*basis);
            parts[Calf+j]=HelmLink.At(B,knee,Align(Transform(C-B,basis),heel-knee)*basis);
            var foot=native?Id:cadian?Y(-.33f*s):Y(s>0?.083f:.78f);
            parts[Boot+j]=HelmLink.At(C,heel,Y(.08f*s)*foot);
            // Starboard cyclic, port collective. Both original handles move
            // about their own floor pivot and the hand solves to that grip.
            var tilt=i==1?X(-.081f*pitch)*Z(-.094f*roll):X(-.094f*power);
            var post=Controls[i]=HelmLink.At(Pivot(s),Pivot(s),tilt);
            A=Rest[limb.Shoulder];B=Rest[limb.Elbow];C=Rest[limb.Hand];
            p=jacket.Apply(A);
            var palm=native?Y(-.14f*s)*X(-1.26f)*Z(-.006f*s):
                     cadian?Y(-.138f*s)*X(-.585f):i==1?new Quaternion(-.14698279f,.07948577f,.79422714f,.58419288f):Y(-1.105f)*X(-.21f);
            var localGrip=native?new Vector3(-.049f*s,.008f,.116f):cadian?
                 new Vector3(-.028f*s,-.006f,.101f):i==1?new Vector3(-.016f,-.021f,.093f):new Vector3(-.030f*s,-.025f,.113f);
            var wrist=Wrist[i]=post.Apply(Neutral(s)-localGrip);
            var mid=Elbow[i]=Join(p,wrist,new Vector3(.53f*s,-.90f,-.78f),Distance(A,B),Distance(B,C),out float slack);
            Limit=Max(Limit,slack);
            var arm=Align(Transform(B-A,jacket.Rotation),mid-p)*jacket.Rotation;
            var lower=Align(Transform(C-B,jacket.Rotation),wrist-mid)*jacket.Rotation;
            parts[Upper+j]=HelmLink.At(A,p,arm);
            parts[Lower+j]=HelmLink.At(B,mid,lower);
            parts[Palm+j]=HelmLink.At(C,wrist,tilt*palm);
            parts[Plate+j]=HelmLink.At(A,p,Quaternion.Slerp(jacket.Rotation,arm,.48f));
        }
        for(int i=0;i<Links.Length;i++)Links[i]=parts[groups[i]];
        begun=true;
        return Limit<.03f;
    }
}
