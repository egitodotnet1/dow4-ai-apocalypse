using System;
using System.IO;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

internal readonly record struct LastPiece(bool Present,Vector3 Root,Quaternion Angle,Vector3 Middle,Vector3 Half);
internal readonly record struct ScrapPose(Vector3 Root,Quaternion Angle);

// This model begins at lethal contact. All elements use the last witnessed
// matrices, then become cosmetic world-space debris. The first eighteen indices
// are the original rig, followed by the hull skins from the plate bank.
internal sealed class Breakup
{
    internal const int Count=18,Capacity=Count+PlateBank.Limit;
    internal const float Life=8.8f,Gravity=14.7f,Range=1350,Reach=108;
    const int Rate=120;
    const float Step=1f/Rate;
    internal readonly bool Ork;
    internal readonly LastPiece[] Last=new LastPiece[Count];
    internal readonly ScrapPose[] Shown=new ScrapPose[Capacity];
    internal readonly bool[] Draw=new bool[Capacity];
    internal readonly Func<float,float,float> Height;
    internal Vector3 Hit {get;private set;}
    internal Vector3 Origin {get;private set;}
    internal long Key {get;private set;}
    internal bool Active {get;private set;}
    internal float Age {get;private set;}
    internal int Bounces {get;private set;}
    internal int Rejected {get;private set;}
    internal bool HasLast {get;private set;}
    internal Vector3 Hull {get;private set;}
    internal Vector3 Direction {get;private set;}
    internal Vector3 SpinAxis {get;private set;}
    internal uint Seed {get;private set;}
    internal int Total=>Count+(bank?.Parts.Length??0);
    internal bool Fractured=>bank!=null;
    internal Vector3 Centre(int i)=>Shown[i].Root+Transform(rest[i].Middle,Shown[i].Angle);
    internal Vector3 Start(int i)=>rest[i].Root+Transform(rest[i].Middle,rest[i].Angle);
    readonly Debris[] flights=new Debris[Capacity];
    readonly LastPiece[] rest=new LastPiece[Capacity];
    readonly int[] group=new int[Capacity];
    readonly float[] tops=new float[Capacity];
    PlateBank bank;
    double clock;
    int steps;

    struct Debris
    {
        internal Vector3 Start,Current,Velocity,Kick,Slip,Axis;
        internal Quaternion Turn;
        internal float Spin,Whip,Drag,Ground,Lower,End,Extent,Bury;
        internal bool Exists,Rest,Done;
        internal int Landings;
    }
    internal Breakup(bool ork,Func<float,float,float> floor)
    {
        Ork=ork;
        Height=floor??throw new ArgumentNullException(nameof(floor));
        for(int i=0;i<Capacity;i++)group[i]=i;
        if(ork){group[9]=2;group[11]=10;}
        else group[12]=2;
    }

    internal void Load(Stream stream,PlateBank.IView view=null)
    {
        if(Active||bank!=null)throw new InvalidOperationException("Load an unoccupied bank once");
        bank=new PlateBank(stream,Ork,view);
    }

    internal static bool Finite(Vector3 v)=>float.IsFinite(v.LengthSquared());
    internal static bool Valid(Quaternion q)=>q.LengthSquared()>.995f&&q.LengthSquared()<1.005f;
    internal static float Next(ref uint x)
    {
        x=unchecked(1664525*x+1013904223);
        return (x>>8)*(1f/16777216f);
    }
    static Vector3 Unit(Vector3 v,Vector3 backup)=>v.LengthSquared()>.00001f?Normalize(v):backup;
    static Vector3 Flat(Vector3 v)=>new(v.X,0,v.Z);
    static float Sat(float v)=>Math.Clamp(v,0,1);
    internal void Clear()
    {
        Active=false;
        Age=0;
        Array.Clear(Draw,0,Capacity);
        Array.Clear(flights,0,Capacity);
    }

    internal bool Launch(long key,Vector3 impact,Vector3 travel,Vector3 velocity,bool observed)
    {
        // A denied sight consumes that event key. Never reveal a stale death.
        if(HasLast&&Key==key){if(!observed)Clear();return false;}
        Clear();
        HasLast=true;Key=key;
        if(!observed||!Last[0].Present||!Finite(impact)||!Finite(travel)||!Finite(velocity)||
            travel.LengthSquared()<.0001f||velocity.LengthSquared()>45*45)return false;
        Origin=Last[0].Root;
        if(!Finite(Origin)||DistanceSquared(impact,Origin)>20*20)return false;
        int count=0;
        for(int i=0;i<Count;i++)
        {
            ref readonly var s=ref Last[i];
            if(!s.Present)continue;
            if(!Finite(s.Root)||!Finite(s.Half)||!Finite(s.Middle)||!Valid(s.Angle)||
                !Last[group[i]].Present||s.Half.LengthSquared()>16*16||s.Half.X<0||
                s.Half.Y<0||s.Half.Z<0||DistanceSquared(Origin,s.Root+Transform(s.Middle,s.Angle))>18*18)
                return false;
            ++count;
        }
        if(count!=(Ork?12:10)||!Last[2].Present||(Ork&&!Last[13].Present))return false;
        Hit=impact;
        Direction=Normalize(travel);
        SpinAxis=Unit(Cross(UnitY,Direction),UnitX);
        Hull=Origin+Transform(new Vector3(0,Ork?3.45f:2.48f,-.5f),Last[0].Angle);
        Seed=unchecked((uint)key^(uint)((ulong)key>>32)^(Ork?0x82391adau:0x3cd24fe1u));
        Last.AsSpan().CopyTo(rest);
        // No unbroken body survives, including when a viewer is missing cut data.
        rest[0]=default;
        if(Ork)rest[13]=default;
        for(int i=Count;i<Total;i++)
        {
            ref readonly var p=ref bank.Parts[i-Count];
            rest[i]=Last[p.Parent] with {Middle=p.Centre,Half=Max(p.High-p.Centre,p.Centre-p.Low)};
        }
        for(int i=0;i<Total;i++)
        {
            ref readonly var s=ref rest[i];
            tops[i]=float.PositiveInfinity;
            if(bank!=null&&s.Present&&bank.Skin[i]==null)return false;
            if(!s.Present)continue;
            Draw[i]=true;
            Shown[i]=new(s.Root,s.Angle);
            if(group[i]==i)LaunchPiece(i,velocity);
        }
        Active=true;clock=0;steps=0;Rejected=0;Bounces=0;
        return true;
    }

    void LaunchPiece(int i,Vector3 velocity)
    {
        ref readonly var p=ref rest[i];
        Vector3 centre=p.Root+Transform(p.Middle,p.Angle);
        uint seed=unchecked(Seed+(uint)(i+23)*0x9E3779B9u);
        bool plate=i>=Count,gun=i==1||i==2||i==10;
        float area=plate?bank.Parts[i-Count].Area:gun?36:12;
        float weight=Sat((area-7)/64);
        Vector3 offset=centre-Hull;
        float height=centre.Y-Origin.Y;
        bool low=plate&&height<2.32f;
        var forward=Unit(Flat(Direction),UnitZ);
        var right=SpinAxis;
        float along=Dot(offset,forward);
        float cross=Dot(offset,right);
        float jet=Sat(.5f+.105f*along);
        float radius=Distance(centre,Hit+Direction*Dot(centre-Hit,Direction));
        float core=1-Sat(radius*.126f);
        // First tear the target on the axis of the round. Fast exit-side
        // pressure acts on the plates before the lower, longer air pulse
        // sweeps through the breach. Large assemblies lag behind light skins.
        float yield=(plate?(low?.69f:.94f):gun?.63f:1.12f)*(1-.24f*weight);
        float drive=yield*(.72f+.51f*jet+.21f*core)*(.78f+.43f*Next(ref seed));
        float fan=Sat(Abs(cross)*.18f)*Sign(cross);
        float peel=fan*.307f+(Next(ref seed)-.5f)*.408f;
        float loft=(low?.093f:gun?.185f:.192f)+Next(ref seed)*(low?.187f:.37f);
        var body=forward+right*peel;
        var speed=velocity*.18f+body*(34.5f*drive);
        speed.Y=(low?3.8f:6.4f)+loft*20.5f*drive+1.2f*Next(ref seed);
        var punch=forward*(94f*drive)+right*(76f*drive*peel+fan*12);
        punch.Y=(low?3.3f:8.9f)+loft*31f*drive;
        var slip=(forward+right*(peel*.76f))*(67f*drive);
        slip.Y=(low?2.1f:6.1f)*drive;
        // The plates roll about the off-centre load rather than pinwheeling
        // as a single assembly. Keep the heavy bore slower than loose plates.
        var torque=Cross(centre-Hit,Direction);
        var moment=Unit(Unit(torque,right)+new Vector3(Next(ref seed)-.5f,Next(ref seed)-.5f,
                            Next(ref seed)-.5f)*1.26f,right);
        float sign=Next(ref seed)<.28f?-1:1;
        flights[i]=new Debris{Exists=true,Start=centre,Current=centre,Turn=Quaternion.Identity,
            Velocity=speed,Kick=punch-slip,Slip=slip,Axis=moment,Spin=sign*(3.74f+7.91f*Next(ref seed))*(1-.57f*weight),
            Whip=sign*(8+19*Next(ref seed))*(1-.52f*weight),Drag=.913f+.405f*Next(ref seed)+.73f*Sat((drive-.81f)*1.97f),
            End=Life-1.23f*Next(ref seed),Extent=p.Half.Length()};
    }

    // Each grouped assembly is tested as one rigid body. A tilted barrel or
    // coax can touch first. Rest contact uses every unique donor position once.
    float Edge(int i,in Debris s,bool exact,out float top)
    {
        float floor=float.PositiveInfinity;
        top=float.NegativeInfinity;
        for(int j=i;j<Total;j++)
        {
            if(group[j]!=i||!rest[j].Present)continue;
            var p=rest[j];
            var q=Quaternion.Normalize(s.Turn*p.Angle);
            bool relative=!exact&&j>=Count;
            Vector3 start=s.Current+Transform(p.Root-s.Start,s.Turn);
            if(relative)start+=Transform(p.Middle,q);
            var points=exact?bank.Skin[j]:relative?bank.Parts[j-Count].Footprint:bank.Rim[j];
            float highest=float.NegativeInfinity;
            foreach(var v in points)
            {
                var at=start+Transform(v,q);
                float diff=at.Y-Height(at.X,at.Z);
                floor=Min(floor,diff);
                highest=Max(highest,diff);
            }
            if(exact)tops[j]=highest;
            top=Max(top,highest);
        }
        return floor;
    }
    void Plant(int i,ref Debris s)
    {
        if(bank==null){s.Bury=2*s.Extent+2;return;}
        float clearance=Edge(i,s,true,out float top);
        if(!float.IsFinite(clearance)||!float.IsFinite(top)){s.Done=true;return;}
        // Allow a few centimetres of penetration where plates cut into sand.
        float down=clearance+Min(.074f,.019f+.010f*s.Extent);
        s.Current.Y-=down;
        s.Bury=Max(.1f,top-down+.10f);
        for(int j=i;j<Total;j++)if(group[j]==i)tops[j]-=down;
    }
    void StepPiece(int i,ref Debris piece,float dt,bool commit)
    {
        if(!piece.Exists||piece.Done||piece.Rest)return;
        var v=piece.Velocity;
        float drag=Exp(-dt*piece.Drag);
        float integral=(1-drag)/piece.Drag;
        // Short impulse with a fast decay, followed by free flight under the
        // same world gravity as loose equipment. Integrate at fractional ticks too.
        float onset=Exp(-dt*21),delta=(1-onset)/21;
        float wind=Exp(-dt*4.6f),wake=(1-wind)/4.6f;
        piece.Current+=piece.Kick*delta+piece.Slip*wake+new Vector3(v.X*integral,(v.Y-.5f*Gravity*dt)*dt,v.Z*integral);
        piece.Kick*=onset;
        piece.Slip*=wind;
        v=new(v.X*drag,v.Y-Gravity*dt,v.Z*drag);
        var q=Quaternion.CreateFromAxisAngle(piece.Axis,piece.Spin*dt+piece.Whip*delta);
        piece.Whip*=onset;
        piece.Turn=Quaternion.Normalize(q*piece.Turn);
        piece.Spin*=Exp(-.33f*dt);
        piece.Velocity=v;
        if(!Finite(piece.Current)||DistanceSquared(piece.Current,Origin)>Reach*Reach)
        {piece.Done=true;if(commit)++Rejected;return;}
        if(piece.Current.Y>Origin.Y+piece.Extent+10)return;
        float ground=Height(piece.Current.X,piece.Current.Z);
        // The rim can be over 60 m below the road. Keep a falling piece
        // airborne above that cliff and let gravity take it out of sight.
        if(!float.IsFinite(ground)||ground>Origin.Y+12)
        {piece.Done=true;if(commit)++Rejected;return;}
        if(ground<-59&&piece.Current.Y<Min(-59,Origin.Y-52)-piece.Extent){piece.Done=true;return;}
        float margin=i==2||i==10?2.7f:.4f;
        if(piece.Current.Y>ground+piece.Extent+margin)return;
        if(bank!=null)piece.Lower=Edge(i,piece,false,out _);
        else
        {
            var y=Transform(UnitY,Quaternion.Conjugate(piece.Turn*rest[i].Angle));
            piece.Lower=piece.Current.Y-ground-Dot(Vector3.Abs(y),rest[i].Half);
        }
        if(!float.IsFinite(piece.Lower)){piece.Done=true;return;}
        if(piece.Lower>=0)return;
        piece.Current.Y-=piece.Lower;
        if(v.Y+piece.Kick.Y+piece.Slip.Y>=0)return;
        piece.Ground=ground;
        piece.Spin*=-.42f;
        piece.Kick*=.35f;piece.Slip*=.35f;
        v.X*=.57f;v.Z*=.57f;
        v.Y*=-.256f;
        ++piece.Landings;
        if(commit)++Bounces;
        if(piece.Landings>=3||v.Y<.83f)
        {
            piece.Rest=true;
            if(commit)Plant(i,ref piece);
        }
        piece.Velocity=v;
    }

    internal bool Tick(float dt,Vector3 eye,Quaternion gaze,bool visible)
    {
        if(!Active)return false;
        if(!visible||!Finite(eye)||!Valid(gaze)||DistanceSquared(eye,Origin)>Range*Range||
           !float.IsFinite(dt)||dt<0||dt>.40f||clock+dt>=Life)
        {Clear();return false;}
        clock+=dt;Age=(float)clock;
        int goal=(int)(clock*Rate+1e-7);
        while(steps<goal)
        {
            ++steps;
            for(int i=0;i<Total;i++)
            {
                ref var s=ref flights[i];
                if(s.Exists&&steps<Rate*s.End)StepPiece(i,ref s,Step,true);
            }
        }
        float remainder=Max(0,Age-steps/(float)Rate);
        for(int i=0;i<Total;i++)
        {
            if(!rest[i].Present)continue;
            int id=group[i];
            var s=flights[id];
            if(remainder>.0000001f)StepPiece(id,ref s,remainder,false);
            Draw[i]=!s.Done&&Age<s.End;
            if(!Draw[i])continue;
            var part=rest[i];
            var pivot=s.Current;
            if(s.Rest)
            {
                // Follow a settling sand surface without attaching to a live body.
                var h=Height(pivot.X,pivot.Z);
                if(!float.IsFinite(h)||Abs(h-s.Ground)>6){Draw[i]=false;continue;}
                pivot.Y+=h-s.Ground;
            }
            float submerge=Sat(1-(s.End-Age)*.57f);
            float depth=s.Bury*submerge*submerge*(3-2*submerge);
            if(s.Rest&&depth>=tops[i]){Draw[i]=false;continue;}
            pivot.Y-=depth;
            Shown[i]=new(pivot+Transform(part.Root-s.Start,s.Turn),Quaternion.Normalize(s.Turn*part.Angle));
        }
        return true;
    }
}
