using System;
using System.IO;
using System.Numerics;
using Demeisen.F30.Rig;
using Demeisen.F30.Foundation;
using static Demeisen.F30.Foundation.Hinge;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// Terrain-derived paired plants. Engine coordinates are in metres, motion keys are in the bind frame.
internal sealed class Parade
{
    const double CraterCycle=10.8;
    internal double Period {get;}
    readonly bool longMarch;
    readonly float transfer;
    internal const float Scale=1.5f;
    const float Rad=MathF.PI/180f;
    const float Swing=3.722f;
    internal readonly record struct Plant(Vector3 Center,Vector3 Sole,Quaternion Turn);
    internal readonly record struct Station(Vector3 Center,Quaternion Yaw,Plant Left,Plant Right)
    {
        internal Plant Shoe(int side)=>side==0?Left:Right;
    }
    internal readonly Station[] Sites;
    internal readonly Machine Rig;
    internal readonly Pose[] Local,Model;
    internal Pose Root {get;private set;}
    internal Vector3 World(Vector3 local)=>Root.Position+Transform(local*Scale,Root.Rotation);
    internal Quaternion Spin(Quaternion turn)=>Quaternion.Normalize(Root.Rotation*turn);
    internal float MaxSeat,MaxBend,MaxSlip,MaxHose,MinStroke=float.MaxValue;
    internal int Sequences=>Sites.Length;
    internal double Duration=>Period*Sequences;
    internal int Index {get;private set;}
    internal float Phase {get;private set;}
    internal int LastLeg {get;private set;}
    internal int ElevationCycles {get;private set;}
    internal float HeelLift=1;
    readonly Pose[] shoes=new Pose[2];
    readonly Vector3[] heel=new Vector3[2];
    readonly Vector3[] hips=new Vector3[2];
    internal readonly float[] Raised=new float[2];
    readonly Pose[] home;
    internal float Traverse=0;
    internal float Kick=0;
    static readonly Vector3 CrownPin=new(0,57.6f,1.62f);
    internal double NativeTime=>15*Phase;

    static Quaternion Between(Vector3 a,Vector3 b)
    {
        a=Unit(a);b=Unit(b);
        var q=new Quaternion(Cross(a,b),1+Dot(a,b));
        return Quaternion.Normalize(q);
    }

    public Parade(Machine mechanism,Stream placements)
    {
        Rig=mechanism;
        int bones=Rig.Joints;
        Local=new Pose[bones];
        Model=new Pose[bones];
        home=new Pose[bones];
        Rig.Reset(home);
        using var input=new BinaryReader(placements,System.Text.Encoding.UTF8,true);
        int edition=input.ReadInt32();
        longMarch=edition==0x32444952;
        if(!longMarch && edition!=0x31444952)throw new InvalidDataException("March format");
        int n=input.ReadInt32();
        if(n<50 || n>(longMarch?1100:550))throw new InvalidDataException("March length");
        Period=longMarch?input.ReadDouble():CraterCycle;
        if(longMarch && (!double.IsFinite(Period)||Period<3 || Period>8 || Math.Abs(n*Period-2700)>1e-6))
            throw new InvalidDataException("Patrol duration");
        // Keep acceleration under control as cadence rises. Foot poses remain in battle space.
        transfer=longMarch?(float)Math.Pow(Period/CraterCycle,1.65):1;
        Sites=new Station[n];
        float Next()
        {
            float x=input.ReadSingle();
            if(!float.IsFinite(x)||Math.Abs(x)>1300f)throw new InvalidDataException("Sunreach coordinate");
            return x;
        }
        for(int i=0;i<n;i++)
        {
            var pos=new Vector3(Next(),0,Next());
            var q=Quaternion.CreateFromAxisAngle(UnitY,Next());
            Plant Read()
            {
                Vector3 center=new(Next(),Next(),Next());
                Vector3 anchor=new(Next(),0,Next());
                Vector3 up=Normalize(new Vector3(-Next(),1,-Next()));
                if(up.Y<.97f || Math.Abs(center.Y)>50)throw new InvalidDataException("Heel tilt");
                return new(center,anchor,Quaternion.Normalize(q*Between(UnitY,up)));
            }
            Sites[i]=new(pos,q,Read(),Read());
        }
        if(input.BaseStream.Position!=input.BaseStream.Length)throw new InvalidDataException("Extra pad");
    }

    static float Ease(float f)
    {
        float t=Math.Clamp(f,0f,1f);
        return t*t*t*(10+(6*t-15)*t);
    }


    // The weight of the tower remains over the foot still on the ground.
    internal void Sample(double seconds)
    {
        if(!double.IsFinite(seconds)||seconds<0)throw new ArgumentException("Carrier time");
        double cycles=seconds/Period;
        double boundary=Math.Round(cycles);
        if(Math.Abs(cycles-boundary)<1e-9)cycles=boundary;
        Index=(int)(Math.Floor(cycles)%Sequences);
        Phase=(float)(cycles-Math.Floor(cycles));
        Station one=Sites[Index],two=Sites[(Index+1)%Sequences];
        float t=Phase;
        Station past=Sites[(Index+Sequences-1)%Sequences],future=Sites[(Index+2)%Sequences];
        Vector3 BendRoute(Vector3 h,Vector3 p,Vector3 q,Vector3 f)
        {
            // Periodic cubic, equal first derivative where adjacent stations meet.
            float s=1-t;
            return Lerp(p,q,t*t*(3-2*t))+.5f*t*s*(s*(q-h)-t*(f-p));
        }
        var facing=BendRoute(Transform(UnitZ,past.Yaw),Transform(UnitZ,one.Yaw),
                             Transform(UnitZ,two.Yaw),Transform(UnitZ,future.Yaw));
        var axis=Quaternion.CreateFromAxisAngle(UnitY,MathF.Atan2(facing.X,facing.Z));
        Root=new Pose(BendRoute(past.Center,one.Center,two.Center,future.Center),axis);
        var back=Quaternion.Conjugate(axis);
        Rig.Sample(Local,NativeTime);
        // The bank contains a scripted salvo. In the battle only a confirmed target may fire.
        Local[9]=home[9];
        Local[10]=home[10];
        Local[11]=home[11];
        for(int i=118;i<=133;i++)Local[i]=home[i];
        Local[16]=home[16];Local[17]=home[17];Local[21]=home[21];Local[23]=home[23];
        Local[134]=new Pose(home[134].Position-.86f*UnitX,home[134].Rotation);
        Local[135]=new Pose(home[135].Position+.86f*UnitX,home[135].Rotation);
        for(int i=0;i<2;i++)
        {
            var prev=one.Shoe(i);var next=two.Shoe(i);
            // The long patrol alternates every half-cycle with two short periods of double support.
            float u=longMarch?Math.Clamp((t-.033f-.5f*i)/.434f,0,1):
                Math.Clamp((t-(i==0?.078f:.404f))/(i==0?.284f:.263f),0,1);
            float frac=Ease(u);
            float h=4*u*(1-u);
            float hump=h*h*h;
            Raised[i]=hump;
            Vector3 anchor=Lerp(prev.Center,next.Center,frac);
            Vector3 relative=Transform(anchor-Root.Position,back)/Scale;
            relative.Y+=Swing*hump*HeelLift*(longMarch?.716f:1f);
            var rot=Quaternion.Normalize(back*Quaternion.Slerp(prev.Turn,next.Turn,frac));
            rot=Quaternion.Normalize(rot*Quaternion.CreateFromAxisAngle(UnitX,Rad*3.1f*(1-2*u)*hump));
            var part=At(rot,prev.Sole,relative);
            shoes[i]=part;
            var leg=LeverData.Table[i];
            heel[i]=Move(part,leg.Ankle);
            Local[leg.Shoe]=part;
        }
        // The inspection reel turns to both demonstration targets and takes a scripted hit.
        // For a continuous patrol the turn belongs to the route and the trunnion follows a live unit.
        // A periodic, load-bearing movement around the waist leaves feet free to follow the ground.
        float phase=2f*MathF.PI*t;
        float weight=transfer*MathF.Sin(phase+(longMarch?0f:.285f));
        float lift=transfer*MathF.Cos(2f*(phase+(longMarch?0f:.296f)));
        float rock=transfer*MathF.Sin(phase-.182f);
        var hipCenter=new Vector3(0,51.1f,2.05f);
        var lean=Quaternion.CreateFromYawPitchRoll(.39f*Rad*weight,Rad*(.294f-.114f*lift),Rad*.684f*weight);
        var steer=Quaternion.CreateFromYawPitchRoll(Rad*(Traverse+.719f*rock),
                  Rad*(Kick-.117f*lift),-Rad*.432f*rock);
        Local[6]=At(steer,CrownPin,CrownPin);
        // Interpolate the bearing points below the soles. The tower must not rise by half
        // a step every time the free leg clears a ridge.
        Vector3 Stand(Plant p,float x)
        {
            var axisOffset=Transform(new Vector3(x,0,.48f)-p.Sole,p.Turn);
            return p.Center+Scale*axisOffset;
        }
        Vector3 Ground(Station site)=>(Stand(site.Left,-18.46f)+Stand(site.Right,18.46f))*.5f;
        Vector3 middle=Transform(BendRoute(Ground(past),Ground(one),Ground(two),Ground(future))-Root.Position,back)/Scale;
        float seatHeight=longMarch?-1.91f:-1.247f;
        Vector3 shift=new(2.733f*weight,seatHeight+.137f*lift,.167f*transfer*MathF.Cos(phase-.52f));
        Vector3 hipsAt=hipCenter+middle-new Vector3(0,0,.48f)+shift;
        var basePose=At(lean,hipCenter,hipsAt);
        // Smooth the two reach limits before either leg goes rigid.
        static float Settle(float x,float y)
        {
            float d=x-y;
            return .5f*(x+y-MathF.Sqrt(d*d+.62f*.62f));
        }
        float lower=0;
        for(int i=0;i<2;i++)
        {
            var leg=LeverData.Table[i];
            var h=Move(basePose,leg.Hip);
            var d=h-heel[i];
            float span=(float)(leg.Femur+leg.Calf)-.115f;
            float reach=MathF.Sqrt(span*span-d.X*d.X-d.Z*d.Z);
            lower=Settle(lower,reach-d.Y);
        }
        float seat=Math.Min(0,lower);
        if(!float.IsFinite(seat)||seat< -9)throw new ArithmeticException("Pelvis beyond support");
        MaxSeat=Math.Max(MaxSeat,-seat);
        if(seat<0)ElevationCycles++;
        Pose pelvis=new(basePose.Position+UnitY*seat,lean);
        Local[5]=pelvis;
        for(int i=0;i<2;i++)
        {
            LastLeg=i;
            var link=LeverData.Table[i];
            hips[i]=Move(pelvis,link.Hip);
            Actuate(link,pelvis,hips[i],heel[i]);
        }
        Rig.World(Local,Model);
    }

    void Actuate(Linkage leg,Pose pelvis,Vector3 hip,Vector3 ankle)
    {
        var knee=Bend(hip,ankle,Transform(UnitZ,pelvis.Rotation),leg.Femur,leg.Calf);
        MaxBend=Math.Max(MaxBend,Distance(hip,knee));
        // Use the original length and normals for both rigid links. Both pins remain attached.
        var upper=At(Between(leg.Knee-leg.Hip,knee-hip),leg.Hip,hip);
        var lower=At(Between(leg.Ankle-leg.Knee,ankle-knee),leg.Knee,knee);
        Local[leg.Thigh]=Relative(pelvis,upper);
        Local[leg.Shin]=Relative(upper,lower);
        MaxSlip=Math.Max(MaxSlip,Math.Max(Distance(Move(upper,leg.Knee),knee),Distance(Move(lower,leg.Ankle),ankle)));
        foreach(var cylinder in leg.Rams)
        {
            Vector3 p=Move(upper,cylinder.Head),q=Move(lower,cylinder.Pin);
            float length=Distance(q,p);
            float bound=Math.Max(cylinder.CaseLength,cylinder.RodLength)+cylinder.Inset;
            float clearance=Math.Min(length-bound,cylinder.CaseLength+cylinder.RodLength-length);
            MinStroke=Math.Min(MinStroke,clearance);
            var turn=Carry(cylinder.Pin-cylinder.Head,q-p,cylinder.Guide,Transform(cylinder.Guide,upper.Rotation));
            Local[cylinder.Sleeve]=Relative(pelvis,At(turn,cylinder.Head,p));
            Local[cylinder.Rod]=Relative(pelvis,At(turn,cylinder.Pin,q));
        }
        Vector3 intake=Move(pelvis,leg.Hose.Seat),exit=Move(lower,leg.Hose.End);
        MaxHose=Math.Max(MaxHose,Distance(intake,exit)/leg.Hose.Length);
        Service.Reach(leg.Hose,pelvis,lower,Local);
    }
}
