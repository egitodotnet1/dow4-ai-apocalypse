using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// All coordinates in metres. Every nonempty mesh has indexed faces in
// world space. A frame never retains the previous camera's geometry.
internal enum EruptionPass { Granite, Refraction, Vapour, Fire, Mist, Hot }
internal readonly record struct EruptionVertex(Vector3 Point,Vector3 Normal,Vector2 UV);

internal sealed class EruptionMesh
{
    internal readonly EruptionPass Pass;
    internal readonly EruptionVertex[] Data;
    internal readonly int[] Faces;
    internal int Count,Used,Missed;
    internal ReadOnlySpan<EruptionVertex> Vertices=>Data.AsSpan(0,Count);
    internal ReadOnlySpan<int> Indices=>Faces.AsSpan(0,Used);
    internal EruptionMesh(EruptionPass pass,int capacity)
    {
        Pass=pass;
        Data=new EruptionVertex[capacity];
        Faces=new int[6*capacity];
    }
    internal void Reset(){Count=Used=Missed=0;}
    internal bool Space(int n)
    {
        if(n>=0&&Count+n<=Data.Length&&Used+6*n<=Faces.Length)return true;
        Missed++;
        return false;
    }
    internal void Add(Vector3 point,Vector3 normal,Vector2 uv)
        =>Data[Count++]=new(point,normal,uv);
    internal void Tri(int a,int b,int c)
    {
        Faces[Used++]=a;Faces[Used++]=b;Faces[Used++]=c;
    }
    internal void Quad(int a,int b,int c,int d)
    {
        Tri(a,b,c);Tri(c,d,a);
    }
    internal void Cell(int stride)
    {
        int k=Count-1;
        Quad(k-stride-1,k-stride,k,k-1);
    }
}

// Effects are subordinated to a single observer's approved contact.
// Curved refraction, dynamic geometry and optically integrated flow atlases
// all run on the same simulation clock. No physics writes or new targets.
internal sealed partial class Eruption
{
    readonly EruptionMesh dirt=new(EruptionPass.Granite,9216);
    readonly EruptionMesh shock=new(EruptionPass.Refraction,11520);
    readonly EruptionMesh mist=new(EruptionPass.Vapour,11520);
    readonly EruptionMesh fire=new(EruptionPass.Fire,17920);
    readonly EruptionMesh haze=new(EruptionPass.Mist,17408);
    readonly EruptionMesh heat=new(EruptionPass.Hot,10752);
    internal readonly EruptionMesh[] Parts;
    internal int Clipped {get;private set;}
    internal int Faces {get;private set;}
    internal Vector3 Eye=>eye;
    internal const float Scale=11.5f;
    readonly Func<float,float,float> terrain;
    readonly Func<float,float,float> initial;
    readonly Func<float,float,float> final;
    Vector3 eye,screenX,screenY,sight;
    RailShot shot;
    GroundStrike field;
    float t;
    int budget;
    internal Eruption(Func<float,float,float> terrainNow,Func<float,float,float> before,
                      Func<float,float,float> resting)
    {
        terrain=terrainNow;initial=before;final=resting;
        Parts=new[]{dirt,shock,mist,fire,haze,heat};
    }
    internal void Clear()
    {
        shot=default;field=default;
        Faces=Clipped=plumes=0;
        foreach(var p in Parts)p.Reset();
    }
    static float Sat(float u)=>Math.Clamp(u,0,1);
    static float Smooth(float a,float b,float u)
    {
        float v=Sat((u-a)/(b-a));
        return v*v*(3-2*v);
    }
    static Vector3 Norm(Vector3 p,Vector3 fallback)=>p.LengthSquared()>.000001f?Normalize(p):fallback;
    static float Random(int i,int seed)
    {
        uint s=unchecked((uint)(i*0x6d2b79f5)^(uint)seed*0xb5297a4du);
        s=(s^(s>>16))*0x7feb352du;
        s=(s^(s>>15))*0x846ca68bu;
        return ((s^(s>>16))>>8)*(1f/16777216f);
    }
    static float Signed(int i,int seed)=>2*Random(i,seed)-1;
    static float Drag(float age,float friction)=>(1-Exp(-age*friction))/friction;
    static Vector2 Shade(int colour,float coverage)=>new((colour+.5f)/32,(.5f+255*Sat(coverage))/256);
    float Ground(Vector3 point)=>terrain!=null?terrain(point.X,point.Z):-294f;
    float Prior(Vector3 point)=>initial!=null?initial(point.X,point.Z):Ground(point);
    float Late(Vector3 point)=>final!=null?final(point.X,point.Z):Ground(point);
    bool InFront(Vector3 p,float r)=>Dot(p-eye,sight)>-r;

    // Debris and emission can be seen at range, but the one local light
    // stays inside the admitted ground event. It follows neither the victim
    // nor the observer. Time is seconds since the metal was struck.
    internal static float BedLight(in GroundStrike ground,float elapsed,out Vector3 point)
    {
        point=default;
        if(!ground.Accepted||!(elapsed>.101f&&elapsed<2.55f))return 0;
        float age=Max(0,elapsed-RailWitness.BreakTime);
        float h=2.47f+8.14f*(1-Exp(-age*4.61f));
        point=ground.Centre+UnitY*h+ground.Forward*(.39f*h);
        float attack=Smooth(.101f,.181f,elapsed);
        float cool=2080000*Exp(-age*5.93f)+825000*Exp(-age*2.33f);
        float noise=.978f+.059f*Sin(32.13f*age)+.036f*Sin(58.77f*age);
        return attack*cool*noise*Smooth(2.55f,1.98f,elapsed);
    }

    internal void Draw(RailWitness witness,Quaternion view)
    {
        Clear();
        if(witness==null||!witness.Active||witness.Charge>0||!Steering.Unit(view))return;
        var gaze=Quaternion.Normalize(view);
        eye=witness.Eye;
        screenX=Transform(UnitX,gaze);screenY=Transform(UnitY,gaze);sight=Transform(UnitZ,gaze);
        shot=witness.Shot;
        t=witness.ImpactAge;
        if((witness.Allowed&Signs.Muzzle)!=0)
            Front(shot.Origin,witness.Age,true);
        if(witness.Allowed==Signs.All&&t<.182f)Crossing(witness.Age,witness.Up);
        if(witness.Hit&&t>=0)
        {
            bool directed=witness.Allowed==Signs.All;
            field=witness.Through?witness.Site:default;
            float d=DistanceSquared(eye,shot.Impact);
            budget=d>1000*1000?1:d>440*440?2:3;
            if(t<3.6f)Entry(directed);
            if(field.Accepted&&terrain!=null)
            {
                if(t<.8f)Turnover();
                if(t<8.51f)Plough();
                if(t<RailWitness.BreakTime+11f)BreakOpen();
                if(t<8.4f)Ballistic();
                Front(field.Centre,t-RailWitness.BreakTime,false);
                TerrainFront(t-RailWitness.BreakTime);
            }
        }
        Frontage(witness);
        ResolvePlumes();
        foreach(var p in Parts){Faces+=p.Used/3;Clipped+=p.Missed;}
    }
}
