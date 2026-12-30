using System;
using System.Numerics;

namespace Princeps.Transit;

// The field stays in the launch frame. Clip its box against the observer's
// near plane, then spend the sample budget on just the projected rectangle.
internal readonly struct RailWindow
{
    internal const float Near=.08f;
    internal readonly Vector3 Eye,Right,Up,Forward;
    internal readonly Vector2 Lower,Upper;
    internal readonly float PixelPitch;
    internal readonly bool Ortho;
    internal bool Plate=>Ortho && MathF.Abs(Forward.X)>.999995f && Eye.X*Forward.X< -15;
    internal bool Visible=>Lower.X<Upper.X&&Lower.Y<Upper.Y;
    RailWindow(Vector3 eye,Vector3 rx,Vector3 uy,Vector3 fz,bool ortho,float pitch,
               Vector2 lower,Vector2 upper)
    {
        Eye=eye;Right=rx;Up=uy;Forward=fz;Ortho=ortho;PixelPitch=pitch;
        Lower=lower;Upper=upper;
    }
    internal static bool Valid(in RailExposurePose p)
    {
        float span=p.View.LengthSquared();
        return p.Allowed&&p.PixelHeight>0&&p.PixelHeight<=32768&&p.Aspect is >.01f and <100
          &&p.OrthoHeight is >=0 and <1000000 &&(p.OrthoHeight>0||p.VerticalFov is >.1f and <179.9f)
          &&p.Axis.LengthSquared() is >1e-6f and <1e8f&&p.Up.LengthSquared() is >1e-6f and <1e8f
          &&Vector3.Cross(p.Up,p.Axis).LengthSquared()>1e-7f&&span is >.95f and <1.05f
          &&p.Eye.LengthSquared()<1e14f&&p.Origin.LengthSquared()<1e14f;
    }
    internal static RailWindow Make(in RailExposurePose p)
    {
        if(!Valid(p))return default;
        var z=Vector3.Normalize(p.Axis);
        var x=Vector3.Normalize(Vector3.Cross(p.Up,z));
        var y=Vector3.Cross(z,x);
        var q=Quaternion.Normalize(p.View);
        Vector3 Local(Vector3 v)=>new(Vector3.Dot(v,x),Vector3.Dot(v,y),Vector3.Dot(v,z));
        Vector3 eye=Local((p.Eye-p.Origin)/RailRay.Scale);
        Vector3 rx=Local(Vector3.Transform(Vector3.UnitX,q));
        Vector3 uy=Local(Vector3.Transform(Vector3.UnitY,q));
        Vector3 fz=Local(Vector3.Transform(Vector3.UnitZ,q));
        bool ortho=p.OrthoHeight>0;
        float height=ortho?p.OrthoHeight/(2*RailRay.Scale):MathF.Tan(p.VerticalFov*(MathF.PI/360));
        float pitch=2*height/p.PixelHeight;
        Vector2 ext=new(height*p.Aspect,height);
        Vector2 lo=ext,hi=-ext;
        Span<Vector3> corners=stackalloc Vector3[8];
        void Put(Vector3 v)
        {
            Vector2 point=new(v.X,v.Y);
            if(!ortho)point/=MathF.Max(Near,v.Z);
            lo=Vector2.Min(lo,point);hi=Vector2.Max(hi,point);
        }
        Vector3 a=RailRay.Min,b=RailRay.Max;
        for(int k=0;k<8;k++)
        {
            Vector3 v=new((k&1)==0?a.X:b.X,(k&2)==0?a.Y:b.Y,(k&4)==0?a.Z:b.Z);
            v-=eye;
            var c=corners[k]=new Vector3(Vector3.Dot(v,rx),Vector3.Dot(v,uy),Vector3.Dot(v,fz));
            if(c.Z>=Near)Put(c);
            for(int bit=1;bit<8;bit<<=1)
            {
                if((k&bit)==0)continue;
                Vector3 other=corners[k-bit];
                if((other.Z<Near)==(c.Z<Near))continue;
                var crossing=Vector3.Lerp(c,other,(Near-c.Z)/(other.Z-c.Z));
                crossing.Z=Near;
                Put(crossing);
            }
        }
        if(lo.X>=hi.X||lo.Y>=hi.Y)return default;
        return new RailWindow(eye,rx,uy,fz,ortho,pitch,Vector2.Max(-ext,lo),Vector2.Min(ext,hi));
    }
    internal void Ray(Vector2 spot,out Vector3 o,out Vector3 d)
    {
        var lateral=Right*spot.X+Up*spot.Y;
        o=Ortho?Eye+lateral:Eye;
        d=Ortho?Forward:Vector3.Normalize(Forward+lateral);
    }
    internal Vector3 ToView(Vector2 spot,float depth)
    {
        float s=Ortho?RailRay.Scale:depth*RailRay.Scale;
        return new Vector3(spot.X*s,spot.Y*s,depth*RailRay.Scale);
    }
}
