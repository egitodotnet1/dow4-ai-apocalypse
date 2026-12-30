using System;
using System.Numerics;
using Demeisen.F30.Rig;
using static System.Numerics.Vector3;
using static Demeisen.F30.Foundation.Hinge;

namespace Princeps.Sunreach;

// All the motion here is relative to the cathedral in original model space, at a common instant.
// Convert once for the physical shot query. The visible transforms are never sampled from a camera.
internal sealed class Works
{
    static readonly Vector3[] Bed={new(4.929f,83.941f,11.531f),new(-4.729f,83.941f,11.531f)};
    static readonly Vector3[] Jaw={new(4.417f,93.51f,11.79f),new(-3.86f,93.51f,11.79f)};
    static readonly Vector3 Pin=new(0,78.772f+6.128f,-2.51f);
    internal const float Surface=85.36f+.354f;
    internal const float BankLimit=.164f;
    internal readonly Pose[] Metals=new Pose[7];
    internal Pose Helm {get;private set;}
    internal float CouplingError {get;private set;}
    internal float Overlap {get;private set;}=float.MaxValue;
    internal float Angle {get;private set;}
    internal Vector2 Wave {get;private set;}
    internal Vector2 Peak {get;private set;}
    Vector2 drift;
    Vector3 last,velocity,inertia;
    float interval;
    int warm;

    static void Match(Screen screen,int slot,Pose binding)
    {
        if(screen==null)return;
        var q=Quaternion.Conjugate(binding.Rotation);
        var matrix=Matrix4x4.CreateFromQuaternion(q);
        matrix.Translation=Transform(-binding.Position*Parade.Scale,q);
        screen.ToRest[slot]=matrix;
    }

    public void Update(Parade course,DeckFrame frame,Screen screen,double clock,float dt)
    {
        var model=course.Model;
        Helm=Relative(model[6],model[19]);
        for(int i=0;i<2;i++)
        {
            Vector3 a=Bed[i],b=Jaw[i],now=Move(Helm,b);
            var old=b-a;
            var rot=Carry(old,now-a,UnitX,UnitX);
            var socket=Metals[i+2]=At(rot,a,a);
            var rod=Metals[i]=At(rot,b,now);
            CouplingError=Math.Max(CouplingError,Math.Max(Distance(Move(socket,a),a),Distance(Move(rod,b),now)));
            float reach=(now-a).Length()-old.Length();
            // Distance from end of the polished rod to the gland at its narrowest lip.
            Overlap=Math.Min(Overlap,4.898f-3.377f-reach);
        }
        Angle=BankLimit*(float)Math.Sin(clock*(4*Math.PI/course.Period)+.41);
        var rocker=Quaternion.CreateFromAxisAngle(UnitX,Angle);
        Metals[4]=At(rocker,Pin,Pin);
        for(int k=0;k<2;k++)
        {
            Vector3 offset=UnitZ*(k==0?2.564f:-2.564f);
            Metals[5+k]=new(Transform(offset,rocker)-offset,Quaternion.Identity);
        }
        for(int i=0;i<7;i++)Match(screen,300+i,Metals[i]);
        if(dt>0 && float.IsFinite(dt))Liquid(frame,dt);
    }

    // The braided line bends gradually along the whole exposed span. Both ends are fixed.
    internal Vector3 Flex(Vector3 v)
    {
        float u=Math.Clamp((v.Y-84.037f)/9.373f,0,1);
        float a=u*u*(3-2*u);
        return Lerp(v,Move(Helm,v),a);
    }

    internal Vector3 FlexNormal(Vector3 v,Vector3 n)
    {
        float a=Math.Clamp((v.Y-84.037f)/9.373f,0,1);
        return Normalize(Lerp(n,Transform(n,Helm.Rotation),a*a*(3-2*a)));
    }

    static float Advance(ref float v,float x,float drive,float k,float rad,float max,float h)
    {
        float rest=drive/(9.81f*k);
        v+=h*(rad*rad*(rest-x)-.53f*rad*v);
        x+=v*h;
        if(MathF.Abs(x)>max)
        {
            x=Math.Clamp(x,-max,max);
            v*=-.18f;
        }
        return x;
    }

    void Liquid(DeckFrame frame,float dt)
    {
        Vector3 current=frame.Project(new Vector3(0,Surface,13.205f)*Parade.Scale);
        if(warm==0 || dt>.308f)
        {
            last=current;
            velocity=inertia=Zero;
            interval=0;
            warm=1;
            return;
        }
        // Consecutive very short frames would magnify quantisation at a long world offset.
        interval+=dt;
        if(interval>=1f/36)
        {
            Vector3 u=(current-last)/interval;
            if(warm==2)
            {
                Vector3 dv=(u-velocity)/interval;
                if(dv.LengthSquared()>100)dv=10*Normalize(dv);
                inertia=Lerp(inertia,dv,1-MathF.Exp(-interval*10));
            }
            last=current;
            velocity=u;
            interval=0;
            warm=2;
        }
        Vector3 push=Transform(-9.81f*UnitY-inertia,Quaternion.Conjugate(frame.Turn));
        int n=Math.Max(1,(int)MathF.Ceiling(dt*80));
        Vector2 w=Wave;
        for(int i=0;i<n;i++)
        {
            w.X=Advance(ref drift.X,w.X,push.X,.63698f,.839f,.086f,dt/n);
            w.Y=Advance(ref drift.Y,w.Y,push.Z,2.43157f,3.010f,.044f,dt/n);
        }
        Wave=w;
        Peak=Vector2.Max(Peak,Vector2.Abs(w));
    }

    internal float Rise(Vector3 v,double time,out Vector3 normal)
    {
        float x=v.X,z=v.Z-13.205f;
        float a=.63698f*x,b=2.43157f*z;
        float h=Wave.X*MathF.Sin(a)+Wave.Y*MathF.Sin(b);
        float dx=Wave.X*.63698f*MathF.Cos(a),dz=Wave.Y*2.43157f*MathF.Cos(b);
        for(int i=0;i<3;i++)
        {
            float p=x-(i-1)*1.694f,q=v.Z-13.276f;
            float r=MathF.Sqrt(p*p+q*q+.0006f);
            float phase=39*r-(float)(time*11.2% (2*Math.PI))+i;
            float amp=.023f*MathF.Exp(-2.48f*r);
            float sin=MathF.Sin(phase);
            h+=amp*sin;
            float slope=amp*(39*MathF.Cos(phase)-2.48f*sin)/r;
            dx+=slope*p;
            dz+=slope*q;
        }
        normal=Normalize(new Vector3(-dx,1,-dz));
        return h;
    }
}
