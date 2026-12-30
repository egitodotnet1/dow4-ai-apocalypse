using System;
using System.Numerics;
using static System.MathF;

namespace Princeps.Sunreach;

// Each action is evaluated at render time. Changes in walking phase follow
// distance travelled in the supporting frame, so the deck's own speed cannot
// make an idle passenger run in place.
internal sealed partial class InfantryMotion
{
    internal readonly InfantrySkin Skin;
    internal readonly PoseKey[] Bones;
    internal Vector3 Muzzle=>Bones[Skin.Muzzle].Pivot;
    internal float Heading {get;private set;}
    internal float Advance {get;private set;}
    internal float Draw {get;private set;}
    internal float Fall {get;private set;}
    internal float Idle {get;private set;}
    float walk,attack,fade,pace,carry;
    bool loaded,dying;
    readonly float cadence;
    readonly ActionTake ready,fallen;

    internal InfantryMotion(InfantrySkin rig,int identity)
    {
        Skin=rig;
        Bones=new PoseKey[rig.Joints];
        legs=new PoseKey[rig.Joints];
        burst=new PoseKey[rig.Joints];
        airborne=new PoseKey[rig.Joints];
        exitPose=new PoseKey[rig.Joints];
        cadence=.9375f+.016f*((identity*5)%9);
        // The Scion Rest check points behind the shoulder and reaches
        // 2.44 m. Its roll against Run crosses a half-turn, flipping the
        // wrist in one frame. Use the donor's low carry on active duty.
        ready=rig.Joints==19?ActionTake.Ready:(ActionTake)((identity*7)%3);
        fallen=(identity&2)==0?ActionTake.Fall:ActionTake.Collapse;
        walk=(identity*.191f)%1;
        Idle=identity*.137f;
    }

    static float Smooth(float x)
    {
        x=Math.Clamp(x,0,1);
        return x*x*(3-2*x);
    }
    static float Seek(float value,float goal,float rate,float dt)=>value+Math.Clamp(goal-value,-rate*dt,rate*dt);
    static float Repeat(float x,float length)=>x-length*Floor(x/length);

    // Cadian left support is centred on frames 46, 13 and 18 respectively.
    // All three leg cycles share one travelled distance phase.
    float Jog=>Smooth((pace-1.14f)/1.30f);
    float Dash=>Smooth((pace-3.88f)/1.62f);
    void Stride(ActionTake kind,float phase,float weight)
    {
        if(weight>0)Skin.Evaluate(kind,Repeat(walk+phase,1)*Skin.Takes[(int)kind].Length,Bones,weight);
    }

    void Fatigues()
    {
        float move=Smooth(Advance);
        Stride(ActionTake.Start,46f/49,move);
        Stride(ActionTake.Run,13f/43,move*Jog);
        Stride(ActionTake.Stop,18f/38,move*Dash);
    }

    void Upper(float reload)
    {
        if(Draw>0)
        {
            float t=Repeat(attack,Skin.Takes[(int)ActionTake.Shoot].Length);
            Skin.Evaluate(ActionTake.Shoot,t,Bones,Smooth(Draw));
        }
        if(reload>0)
        {
            float u=Math.Clamp(1-reload/2.14f,0,1);
            float grip=Smooth(MathF.Min(u,1-u)*8);
            Skin.Evaluate(ActionTake.Throw,u*Skin.Takes[(int)ActionTake.Throw].Length,Bones,grip);
        }
    }

    internal void TurnAft()=>Heading=IEEERemainder(Heading+PI,2*PI);

    internal void Tick(float dt,float metres,float speed,float angle,bool shooting,bool down,bool close,float reload=0,Vector3 travel=default)
    {
        if(!float.IsFinite(dt+metres+speed+angle)||dt<0)throw new ArgumentException("Section motion");
        if(!loaded||dying&&!down)
        {
            Heading=angle;
            stance=0;backing=false;
            Advance=Draw=Fall=attack=fade=pace=carry=0;
            loaded=true;
        }
        dying=down;
        Heading+=Math.Clamp(IEEERemainder(angle-Heading,2*PI),-dt*9,dt*9);
        Heading=IEEERemainder(Heading,2*PI);
        Idle=Repeat(Idle+cadence*dt,Skin.Takes[(int)ready].Length);
        if(!down)
        {
            pace=Seek(pace,speed,22,dt);
            Advance=Seek(Advance,Math.Clamp(speed/.65f,0,1),6,dt);
            Draw=Seek(Draw,shooting?1:0,shooting?4.5f:3.95f,dt);
            if(shooting)attack+=dt;
            else if(Draw<=0)attack=0;
            float stride=LengthOfStep();
            walk=Repeat(walk+Footwork(dt,travel)*Math.Clamp(metres,0,1.65f)/stride,1);
        }
        else
        {
            Fall=Min(Skin.Takes[(int)fallen].Length,Fall+dt);
            fade=Min(1,fade+dt*6);
        }
        Skin.Evaluate(ready,Idle,Bones);
        if(Skin.Regular)Fatigues();
        else if(Skin.Joints==19)
        {
            // Move both grips and the long gun together. A stride starts
            // immediately, but the first two steps need a gentler lift.
            float weight=drive*Smooth(Advance);
            carry=Seek(carry,weight,3.32f,dt);
            if(carry>0||weight>0)
            {
                Skin.Evaluate(ActionTake.Run,walk*Skin.Takes[(int)ActionTake.Run].Length,legs);
                for(int i=0;i<Bones.Length;i++)
                    Bones[i]=PoseKey.Mix(Bones[i],legs[i],Leg(19,i)?weight:carry);
            }
        }
        else if(Advance>0)Skin.Evaluate(ActionTake.Run,walk*Skin.Takes[(int)ActionTake.Run].Length,Bones,drive*Smooth(Advance));
        if(Advance>0)Array.Copy(Bones,legs,legs.Length);
        if(Skin.Regular)Upper(reload);
        if(Draw>0&&!Skin.Regular)
        {
            // Both imported attack clips contain a raise, a keyed burst, then a
            // long recovery. Stay in the burst while the gun is actually active.
            FittedBurst();
        }
        if(Advance>0)Overlay();
        if(down)Skin.Evaluate(fallen,Fall,Bones,Smooth(fade));
        if(close&&speed<.18f&&!down&&Draw<.01f)
        {
            float inhale=.0054f*Sin(Idle*3.47f);
            for(int i=0;i<Bones.Length;i++)
            {
                var b=Bones[i];
                float u=Smooth((b.Pivot.Y/Skin.Height-.44f)*2);
                Bones[i]=new PoseKey(b.Pivot+Vector3.UnitY*(u*inhale),b.Turn);
            }
        }
    }
}
