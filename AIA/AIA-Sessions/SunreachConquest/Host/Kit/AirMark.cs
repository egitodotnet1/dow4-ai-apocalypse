using System;
using System.Numerics;
using static System.MathF;

namespace Sunreach.Sight;

// Top-left pixels. Each of four lines spans Inner..Outer pixels measured
// along its diagonal from Centre. No stroke or dot crosses the opening.
public readonly record struct Ink(Vector2 Centre,float Inner,float Outer,float Stroke,float Alpha)
{
    public float X => Centre.X;
    public float Y => Centre.Y;
    public float Reach => (Inner+Outer)*.5f;
    public float Length => Outer-Inner;
}

// A short visual receipt for the exact world point accepted at impact.
// No lock, tracking, physics query, sound or scene dependency.
public sealed class AirMark
{
    public const float Duration=.145f;
    Vector3 point;
    float age=Duration;
    public bool Active => age<Duration;

    static bool Valid(Vector3 a)=>float.IsFinite(a.X)&&float.IsFinite(a.Y)&&float.IsFinite(a.Z);
    public void Clear(){ age=Duration;point=default; }

    // Pass only a current, permitted, positive-damage event from this pilot.
    // A second hit replaces the previous mark. A miss produces no event.
    public void Confirm(Vector3 worldPoint)
    {
        if(!Valid(worldPoint)){Clear();return;}
        point=worldPoint;
        age=0;
    }

    // Advance existing marks before delivering this tick's new receipts.
    public void Tick(float dt)
    {
        if(!Active)return;
        if(!float.IsFinite(dt)||dt<0||age+dt>=Duration){Clear();return;}
        age+=dt;
    }

    public bool Sample(Vector3 eye,Quaternion turn,float verticalFovDegrees,int width,int height,out Ink mark)
    {
        mark=default;
        if(!Active || width<32 || height<32 || !Valid(eye) ||
            !(verticalFovDegrees>0 && verticalFovDegrees<179.9f) ||
            !(Abs(turn.LengthSquared()-1)<.001f))return false;
        Vector3 p=Vector3.Transform(point-eye,Quaternion.Conjugate(Quaternion.Normalize(turn)));
        if(!Valid(p)||p.Z<=.05f)return false;
        float pixels=.5f*height/Tan(verticalFovDegrees*(PI/360));
        float x=.5f*width+pixels*(p.X/p.Z), y=.5f*height-pixels*(p.Y/p.Z);
        float u=Clamp(height/1080f,.70f,3f);
        float t=age/Duration;
        float fade=Clamp((t-.25f)/.75f,0,1);
        float alpha=(1-fade)*(1-fade)*(1+2*fade);
        float settle=Max(0,1-t*2.5f);
        float inner=(5+settle*settle)*u,outer=inner+6.2f*u;
        float stroke=Max(1.20f,1.82f*u);
        float inset=(outer+.5f*stroke)*.7071067812f;
        // Preserve the full shape. Never pin an off-screen mark to a screen edge.
        if(!(x>=inset && x<=width-inset && y>=inset && y<=height-inset))return false;
        mark=new Ink(new(x,y),inner,outer,stroke,alpha);
        return true;
    }

    static float Clamp(float x,float lo,float hi)=>Math.Clamp(x,lo,hi);
}
