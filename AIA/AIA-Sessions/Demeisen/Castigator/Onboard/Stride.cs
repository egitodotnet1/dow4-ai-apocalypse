// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.F30.Interior;

internal readonly record struct Plant(Vector3 Pivot,float Heading,float Lift)
{
    internal static Plant Between(Plant a,Plant b,float f,float rise)
    {
        Vector3 p=Vector3.Lerp(a.Pivot,b.Pivot,f);
        return new Plant(p+Vector3.UnitY*rise,a.Heading+f*(b.Heading-a.Heading),rise);
    }
}

internal sealed class Stride : IStep
{
    // Per-level end-to-joint measurements, in metres. The contact surfaces carry a single joint.
    static readonly int[] Counts={47273,32180,18451,11230,7442,4370};
    static readonly float[,] End={
        { 0.24009145f, 0.23171831f, 0.38287415f, 0.29179612f },
        { 0.24009145f, 0.23171831f, 0.38287415f, 0.29179612f },
        { 0.24009145f, 0.23178954f, 0.38287415f, 0.29179612f },
        { 0.24211640f, 0.23203278f, 0.38699319f, 0.29450017f },
        { 0.24337358f, 0.22803059f, 0.38067465f, 0.29467288f },
        { 0.25283514f, 0.22246751f, 0.40258777f, 0.29274155f }
    };
    static readonly string[] Family={"L_F_cable","B_cable_hook","L_cable_back","R_cable_spike"};
    static readonly Vector3[] Pad={
        new(-.482f,0,.329f),new(.146f,0,-.541f),
        new(-.497f,0,-.512f),new(.592f,0,.341f)
    };
    internal const int Count=4;
    internal const int Period=26, OnAir=22;
    internal const float Ground=.00045f;
    internal static int Level(int vertices)=>Array.IndexOf(Counts,vertices);
    internal static float Height(int level,int leg)=>End[level,leg]+Ground;
    internal static string Name(int leg)=>Family[leg];
    internal static Vector3 Spin(Vector3 p,float degrees)
    {
        float a=degrees*(MathF.PI/180),s=MathF.Sin(a),c=MathF.Cos(a);
        return new Vector3(c*p.X+s*p.Z,p.Y,c*p.Z-s*p.X);
    }

    readonly Course forecast=new();
    readonly Plant[] tips=new Plant[Count],previous=new Plant[Count],starts=new Plant[Count],ends=new Plant[Count];
    int wait,group;
    bool cycling;
    internal int Swings {get;private set;}
    internal Stride()
    {
        var first=new Course().Current;
        for(int i=0;i<Count;i++)tips[i]=previous[i]=Base(first,i);
    }

    // Widen the front-left plant only through the half-turn. The hem and its cable
    // meet on the inside of the turn. The support holds the chosen spot until takeoff.
    static Vector3 Bearing(int leg,float heading)
    {
        var pad=Pad[leg];
        if(leg==0)
        {
            float phase=Math.Clamp(MathF.Min(heading,180-heading)/24,0,1);
            float bend=phase*phase*(3-2*phase);
            pad=Spin(pad*(1+.045f*bend),-8*bend);
        }
        return Spin(pad,heading);
    }

    static Plant Base(Mark m,int i)
    {
        var p=Bearing(i,(float)m.Yaw);
        p.Z+=(float)m.Z;
        return new Plant(p,(float)m.Yaw,0);
    }

    public void AfterTick(Course route,double heat)
    {
        for(int i=0;i<Count;i++)previous[i]=tips[i];
        if(wait>0) { Lift(); return; }

        var mark=route.Current;
        var ahead=route.Forecast(forecast,Period+OnAir/2,heat);
        if(Math.Abs(ahead.Z-mark.Z)<.001&&Math.Abs(ahead.Yaw-mark.Yaw)<.12)
        {
            int far=-1;
            for(int i=0;i<Count;i++)
            {
                var rest=Base(mark,i);
                if(Vector3.DistanceSquared(tips[i].Pivot,rest.Pivot)>1e-5f||
                    Math.Abs(tips[i].Heading-rest.Heading)>.32f) {far=i;break;}
            }
            if(far<0){cycling=false;return;}
            group=far/2;
        }
        else if(cycling)group=1-group;
        else group=ahead.Yaw>mark.Yaw?1:0;
        cycling=true;
        for(int i=2*group;i<2*group+2;i++)
        {
            starts[i]=tips[i];
            ends[i]=Base(ahead,i);
        }
        wait=Period;
        Swings++;
        Lift();
    }

    void Lift()
    {
        int now=Period-wait+1;
        --wait;
        for(int i=group*2;i<group*2+2;i++)
        {
            int t=now-(i%2)*2;
            if(t<=0)continue;
            if(t>=OnAir) {tips[i]=ends[i];continue;}
            float u=t/(float)OnAir;
            float f=(float)Course.Ease(u);
            float bell=16*u*u*(1-u)*(1-u);
            float span=Vector3.Distance(starts[i].Pivot,ends[i].Pivot);
            float peak=.036f+.091f*Math.Clamp(span/.48f,0,1);
            Plant travel=Plant.Between(starts[i],ends[i],f,peak*bell);
            // Carry the support around the body as its bearing changes. A chord cuts into the robe.
            if(starts[i].Heading!=ends[i].Heading)
            {
                var chord=Vector3.Lerp(Bearing(i,starts[i].Heading),Bearing(i,ends[i].Heading),f);
                var arc=Bearing(i,travel.Heading);
                travel=new Plant(travel.Pivot+(arc-chord),travel.Heading,travel.Lift);
            }
            tips[i]=travel;
        }
    }

    internal Plant InRoom(Course route,int i)
    {
        float f=(float)route.Fraction;
        var a=previous[i];var b=tips[i];
        var c=Plant.Between(a,b,f,0);
        return new(c.Pivot,c.Heading,a.Lift+(b.Lift-a.Lift)*f);
    }

    internal Plant Relative(Course route,int level,int i)
    {
        Mark m=route.Display;
        Plant p=InRoom(route,i);
        Vector3 offset=p.Pivot-new Vector3(0,0,(float)m.Z);
        offset.Y+=Height(level,i);
        return new(Spin(offset,-(float)m.Yaw),p.Heading-(float)m.Yaw,p.Lift);
    }
}
