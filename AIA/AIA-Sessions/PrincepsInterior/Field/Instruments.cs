using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Instrument inputs are the real hull transform and the gunner's look. No change to DW4 navigation.
public sealed class Instruments
{
    int vehicle=-1;
    float stamp;
    Vector3 previous;
    float run;
    public float MetresPerSecond {get;private set;}
    public float Deflection {get;private set;}
    public float Port {get;private set;}
    public float Starboard {get;private set;}
    public const float Scale=18;
    public float Bar=>Math.Clamp(MetresPerSecond*3.6f/60,.001f,1f);
    public float Needle=>120-240*Math.Clamp(MetresPerSecond/Scale,0,1);
    public static float Angle(float hull,float look)=>MathF.IEEERemainder(look-hull,360);
    public void Read(int id,Vector3 position,float azimuth,float look,float side,float ahead,float time)
    {
        float dt=time-stamp;
        if(id<0 || !float.IsFinite(position.LengthSquared()+azimuth+look+side+ahead+time))
            throw new ArgumentException("Missing vehicle telemetry");
        Vector3 change=position-previous;change.Y=0;
        Deflection=Angle(azimuth,look);
        if(vehicle!=id || dt<0 || dt>.42f || change.Length()>Math.Max(.42f,dt*45+.1f))
        {
            MetresPerSecond=Port=Starboard=run=0;
        }
        else if(dt>0)
        {
            run+=change.Length();
            float decay=MathF.Exp(-dt/.138f);
            // Accumulate the actual horizontal path. Slow frames and staggered simulation ticks preserve distance.
            MetresPerSecond=MetresPerSecond*decay+(1-decay)*run/dt;
            run=0;
            float angle=Deflection*Runner.Rad;
            float f=ahead*MathF.Cos(angle)-side*MathF.Sin(angle);
            float steer=side*MathF.Cos(angle)+ahead*MathF.Sin(angle);
            float weight=1-MathF.Exp(-dt/.095f);
            Port+=weight*(Math.Clamp(f+steer,-1,1)-Port);
            Starboard+=weight*(Math.Clamp(f-steer,-1,1)-Starboard);
        }
        else run+=change.Length();
        stamp=time;previous=position;vehicle=id;
    }

    // HUD field of view is vertical. Keep an aperture around an unmodified world ray while zooming.
    public static Vector3 Size(float vertical,float aspect)
    {
        float fraction=MathF.Tan(Math.Clamp(vertical,25,102)*Runner.Rad*.5f)/.974279f;
        return new Vector3(fraction*Math.Clamp(aspect,.8f,3.8f)*.5625f,fraction,1);
    }
}

public sealed partial class Furniture
{
    public static Vector3 Dial(bool bearing)=>new(bearing?.184f:-.184f,-.241f,.308f);
    public static Vector3 Stick(bool right)=>new(right?.381f:-.381f,-.198f,.297f);
    public static Furniture Pointer(bool bearing)
    {
        var part=new Furniture(Weapon.Vehicle);
        var face=Quaternion.Identity;
        // A triangular hull indicator above the bearing dial, a long counterweighted needle above speed.
        if(bearing)
        {
            part.Panel(new(0,0,-5),new(8,33,2),face,4);
            part.Panel(new(-6,16,-5),new(5,20,2),Quaternion.CreateFromAxisAngle(UnitZ,-.54f),4);
            part.Panel(new(6,16,-5),new(5,20,2),Quaternion.CreateFromAxisAngle(UnitZ,.54f),4);
            part.Panel(new(0,-16,-5),new(13,4,2),face,3);
        }
        else
        {
            part.Panel(new(0,10,-5),new(2.2f,40,2),face,3);
            part.Panel(new(0,-10,-4),new(5,9,1),face,5);
        }
        part.Revolve(Zero,face,16,(-9,.12f,2),(-9,4,1),(-8,5,3),(-3,5,0));
        return part;
    }
    void Dashboard()
    {
        var face=Quaternion.Identity;
        for(int hand=0;hand<2;hand++)
        {
            bool bearing=hand==1;
            Vector3 centre=Dial(bearing)*1000;
            Revolve(centre,face,48,(0,.1f,2),(0,33,2),(-5,34,1),(-6,37,3),(-6,39,0),(-4,41,1),
                (1,43,0),(27,43,0),(29,46,1),(35,46,0),(39,49,2),(70,49,2));
            int count=bearing?32:24;
            for(int mark=0;mark<(bearing?count:count+1);mark++)
            {
                var q=Quaternion.CreateFromAxisAngle(UnitZ,bearing?mark*MathF.PI/16:Runner.Rad*(120-10*mark));
                bool major=mark%(bearing?4:6)==0;
                int ink=bearing?(mark==0?3:4):mark>=21?5:3;
                Panel(centre+Transform(new Vector3(0,29,-1),q),new(major?2.4f:1,major?7:3,1),q,ink);
            }
            for(int j=0;j<4;j++)
            {
                var q=Quaternion.CreateFromAxisAngle(UnitZ,MathF.PI*(j*.5f+.25f));
                Revolve(centre+Transform(new Vector3(0,38,0),q),q,8,(-7,.12f,2),(-7,1.7f,1),(-5,2,1));
            }
        }
        // Instrument bridge and a shielded telltale. Keep foreground clear of the live sight window.
        Panel(new(0,-249,342),new(498,56,36),face,0);
        Panel(new(0,-234,317),new(207,41,26),face,2);
        // Lit tape shows ground speed from 0 to 60 km/h. One short mark per 5 km/h.
        Panel(new(0,-238,300),new(167,10,6),face,0);
        for(int i=-6;i<=6;i++)
        {
            Panel(new(13*i,-238,292),new(1.42f,11,1),face,2);
            Panel(new(13*i,-248,292),new(1.6f,i%2==0?5:3,1),face,i==6?5:1);
        }
        int[] segments={63,91,102,125};
        for(int i=0;i<4;i++)
        {
            void Digit(int bits,float center)
            {
                for(int j=0;j<7;j++)
                {
                    if((bits & (1<<j))==0) continue;
                    float x=j is 0 or 3 or 6?0:j<3?2:-2;
                    float y=j switch{0=>4,1 or 5=>2,2 or 4=>-2,3=>-4,_=>0};
                    Panel(new(center+x,-224+y,295),x==0?new(4,1,1):new(1,4,1),face,3);
                }
            }
            float x=52*i-78;
            if(i>0) Digit(segments[i],x-3.3f);
            Digit(63,i==0?x:x+3.3f);
        }
        for(int i=-1;i<=1;i+=2)
        {
            Panel(new(i*96,-228,299),new(18,14,8),face,1);
            Panel(new(i*96,-228,294),new(7,3,4),face,3);
        }
    }

    // Segmented leather fingers wrapped round a vertical tiller. Palm, thumb and cuff follow the lever.
    public static Furniture Tiller(bool right)
    {
        int s=right?1:-1;
        var glove=new Furniture(Weapon.Vehicle);
        glove.Palette[4]=new("Kid leather",53,45,35,.08f,.34f);
        glove.Palette[5]=new("Cuff braid",112,94,58,.29f,.42f);
        var up=Quaternion.CreateFromAxisAngle(UnitX,-MathF.PI*.5f);
        var axis=Quaternion.Identity;
        glove.Revolve(Zero,up,24,(-192,14,0),(-102,14,1),(-96,22,0),(-90,21,3),(-84,16,2),(58,16,2),
            (61,22,0),(65,23,3),(69,22,1),(72,18,0),(72,11,2),(77,10,5),(77,.05f,5));
        for(int n=0;n<8;n++) glove.Ring(Zero,up,29+n*4,16.9f,2,0,16);
        void Section(Vector3 from,Vector3 to,float r,int finish)
        {
            var d=to-from;
            float h=d.Length();
            var q=Quaternion.CreateFromYawPitchRoll(MathF.Atan2(d.X,d.Z),-MathF.Asin(Math.Clamp(d.Y/h,-1,1)),0);
            glove.Revolve(from,q,12,(-r*.69f,.15f,finish),(-r*.53f,.71f*r,finish),(-.1f,r,finish),
                              (h-1,r,finish),(h+r*.43f,.8f*r,finish),(h+.68f*r,.1f,finish));
        }
        // Back of the hand is nearest the camera. Fingertips fold out of sight round the stock.
        var wrist=new Vector3(s*41,-54,-35);
        Section(new(s*34,19,-18),wrist,28,4);
        Section(new(s*18,12,-22),wrist,24,4);
        Section(wrist,new(s*57,-164,-79),35,0);
        glove.Revolve(wrist,Quaternion.CreateFromYawPitchRoll(-s*.30f,1.98f,0),28,
                      (-12,31,2),(-1,36,4),(0,38,5),(4,39,5),(6,40,0),(17,40,4),(21,39,0),(26,39,3),(31,38,2),(44,41,2));
        for(int n=0;n<4;n++)
        {
            var start=new Vector3(s*(28+n),21-n*17,-23+n);
            Vector3 bend=new(s*25,start.Y,15),mid=new(0,start.Y,26),tip=new(-s*20,start.Y,13);
            Section(start,bend,9.3f,4);Section(bend,mid,8.9f,4);Section(mid,tip,8.5f,4);
            Section(start+UnitZ*2-UnitY*3,start+UnitZ*13-UnitY*3,9.6f,2);
        }
        Section(new(s*29,6,-27),new(-s*5,10,-29),13,4);
        Section(new(-s*5,10,-29),new(-s*22,19,-9),11,4);
        glove.Panel(new(s*26,-21,-52),new(25,31,4),Quaternion.CreateFromAxisAngle(UnitZ,s*.17f),2);
        glove.Panel(new(s*26,-21,-55),new(17,3,3),axis,5);
        // Floating finger plates on the outside of a leather glove.
        for(int n=0;n<4;n++)
        {
            var joint=new Vector3(s*(24+n),22-n*17,-39+n);
            var q=Quaternion.CreateFromAxisAngle(UnitZ,-s*.143f);
            glove.Panel(joint,new(21,12,10),q,2);
            glove.Panel(joint-5.3f*UnitZ,new(18,10,4),q,0);
            glove.Panel(joint-7.5f*UnitZ+UnitY*3,new(17,1.6f,1.5f),q,5);
            glove.Revolve(joint+UnitX*(s*6),axis,8,(-8,1.2f,1),(-8,2,1),(-6,2,0));
        }
        var seam=new Vector3(s*36,-17,-48);
        glove.Panel(seam,new(4,54,5),axis,5);
        for(int j=-4;j<=4;j++)
            glove.Panel(seam+new Vector3(0,5.5f*j,-3),new(5,1,1),axis,2);
        return glove;
    }
}
