using System;
using static System.MathF;

namespace Princeps.Field;

// Coordinates in units of one 1080p vertical reference frame. The central
// aiming dot is drawn separately, over a clear eight-pixel radius in the glass.
public static class Glass
{
    public const int Size=1280;
    public readonly record struct Ink(byte R,byte G,byte B,byte A);
    static byte Channel(float f)=>(byte)Math.Clamp((int)(f+.5f),0,255);
    static Ink Steel(float light)=>new(Channel(light*.92f),Channel(light),Channel(light*1.06f),255);
    static Ink Gold(float light)=>new(Channel(light),Channel(light*.73f),Channel(light*.34f),255);
    static float Soft(float d,float r)=>Math.Clamp(r+.5f-d,0,1);
    static float Line(float a,float b)
    {
        // The heavy bars taper toward the fine centre. Keep tick marks away from
        // the point of impact and vary their length by subdivision.
        if(a<9 || b>17)return 0;
        if(a>189)
        {
            float scale=Math.Min(1,(a-189)*.024f);
            return Soft(b,.83f+2.56f*scale);
        }
        int i=(int)Round(a/18);
        float cap=i%5==0?14:i%2==0?8:5;
        float baseMark=Soft(b,.69f);
        return Max(baseMark,Soft(Abs(a-18*i),.73f)*Soft(b,cap));
    }
    public static Ink Sample(float x,float y)
    {
        float r2=x*x+y*y;
        if(r2>536*536)return new(0,0,0,255);
        if(r2<8*8)return default;
        float r=Sqrt(r2);
        if(r>=481)
        {
            float nx=x/r,ny=y/r;
            float cosine=.65f*ny-.64f*nx;
            float glint=Max(0,cosine);
            float turn=Atan2(y,x);
            float slot=Abs(IEEERemainder(turn,.049087385f));
            float step=slot<.004f?0:slot>.020f?1:.35f;
            if(r>=532)return Steel((536-r)*3);
            if(r>=522)return Steel(5+9*step+5*glint);
            if(r>=520)return Steel(21+10*cosine);
            if(r>=513)return Steel(11+6*cosine);
            if(r>=511)return Gold(80+70*cosine);
            if(r>=499)
            {
                float band=Abs(IEEERemainder(turn,.19634954f));
                bool mark=slot<.0022f && (band<.003f || r>506);
                return mark?Gold(133+63*cosine):Steel(15+6*glint);
            }
            if(r>=497)return Steel(42+28*cosine);
            if(r>=494)return Steel(13-8*cosine);
            if(r>=492)return Gold(76-57*cosine);
            if(r>=485)return Steel(8-4*cosine);
            if(r>=483)return Steel(30-18*cosine);
            return new(6,11,14,245);
        }
        float ax=Abs(x),ay=Abs(y);
        float cross=Max(Line(ax,ay),Line(ay,ax));
        float alpha=0;
        if(r>290)
        {
            float v=(r-290)/191;
            alpha=201*v*v*v+26*v;
        }
        // A few dotted spacings on the lower half. These are reference marks,
        // with no damage or ballistic calculation attached to them.
        if(y< -31 && y> -151 && ax>=14 && ax<76)
        {
            float row=Round(ay/36);
            if(ax<=row*18+1)
            {
                float z=IEEERemainder(ax,18);
                float dy=ay-row*36;
                cross=Max(cross,Soft(Sqrt(z*z+dy*dy),1.52f));
            }
        }
        if(cross>0)return new(7,9,10,Channel(alpha+(239-alpha)*cross));
        // A fine illuminated chevron leaves both the centre and the target visible.
        if(ay<17 && ax<=8.5f && y< -8)
        {
            float edge=Soft(Abs(ay-ax*.64f-9.5f),1.06f);
            if(edge>0)return new(229,132,41,Channel(207*edge));
        }
        return new(5,16,22,Channel(alpha));
    }
}

public sealed partial class Runner
{
    public int ZoomIndex {get;private set;}=1;
    public float ScopePower=>ZoomIndex switch{0=>2,1=>3.4f,2=>6,_=>10};
    float power=3.4f;
    float ScopedFov=>2/Rad*Atan(Tan(Fov*Rad*.5f)/power);
    public int DialChanges {get;private set;}
    void Dial(Input c,float dt)
    {
        if(c.Wheel!=0 && c.Aim && Equipped && !Loading && Gun==Weapon.Sniper && !Shoulder)
        {
            int next=Math.Clamp(ZoomIndex+Math.Sign(c.Wheel),0,3);
            if(next!=ZoomIndex) {ZoomIndex=next;DialChanges++;}
        }
        float speed=1-Exp(-31*dt);
        power+=speed*(ScopePower-power);
        if(Abs(ScopePower-power)<.003f || Aim==0) power=ScopePower;
    }
}
