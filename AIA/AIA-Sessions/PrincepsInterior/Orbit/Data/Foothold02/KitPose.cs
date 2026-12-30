using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static Princeps.Field.KitService;

namespace Princeps.Field;

public sealed partial class Runner
{
    public KitService Mechanism {get;private set;}
    public Vector3 KitBore=>Gun switch
    {
        Weapon.Pistol=>new(0,.08965504f,.38766119f),
        Weapon.Dagger=>new(0,0,.4f),
        _=>new(0,.145032f,1.5602f)
    };
    public float Collapse=>Gun==Weapon.Sniper?StockStroke:0;

    static Link Local(Vector3 origin,float yaw=0,float pitch=0,float roll=0)=>
        new(origin,Quaternion.CreateFromYawPitchRoll(yaw,pitch,roll));

    // The tip sweeps across the reticle at the impact time. The reverse cut
    // starts on the opposite side, and a thrust drives the point forward.
    Link KnifePose()
    {
        var waiting=Local(new(.214f,-.218f,.311f),-1.346f,-.404f,-.071f);
        var sprint=Local(new(.251f,-.311f,.313f),-.688f,-.281f,-.344f);
        if(!Cutting)return Link.Mix(waiting,sprint,Run);
        float t=CutPhase;
        Link start,finish,contact;
        float reach;
        if(StrongCut)
        {
            start=Local(new(.211f,-.261f,.252f),-.752f,-.245f,.22f);
            contact=Local(new(.085f,-.064f,.315f),-.218f,-.161f,.66f);
            finish=Local(new(.086f,-.11f,.305f),-.32f,-.16f,.47f);
            reach=.221f/CutDuration;
        }
        else
        {
            bool left=SlashSide>0;
            start=left?Local(new(.299f,-.121f,.288f),-.685f,-.271f,.633f):
                       Local(new(-.101f,-.222f,.306f),-.49f,.165f,-1.235f);
            contact=left?Local(new(.145f,-.092f,.328f),-.383f,-.233f,.383f):
                         Local(new(-.047f,-.076f,.316f),.12f,-.192f,-1.116f);
            finish=left?Local(new(-.146f,-.265f,.364f),-.721f,.208f,-.44f):
                        Local(new(.338f,-.113f,.339f),.321f,-.268f,-.16f);
            reach=.147f/CutDuration;
        }
        // Continuous velocity through contact. A quadratic arc links the three
        // grip positions, and the wrist follows the same smooth eased time.
        float wind=StrongCut?.196f:.134f;
        float across=2*reach-wind;
        if(t<wind)return Link.Mix(waiting,start,Smooth(0,wind,t));
        if(t>across)return Link.Mix(finish,waiting,Smooth(across,1,t));
        float u=Smooth(wind,across,t);
        var mid=2*contact.Shift-.5f*(start.Shift+finish.Shift);
        var p=Lerp(Lerp(start.Shift,mid,u),Lerp(mid,finish.Shift,u),u);
        Quaternion Sweep(float v)=>Quaternion.Slerp(Quaternion.Slerp(start.Turn,contact.Turn,v),
                                                   Quaternion.Slerp(contact.Turn,finish.Turn,v),v);
        // A control orientation alone only pulls the wrist toward the target.
        // Correct the midpoint while retaining continuous motion through it.
        var delta=contact.Turn*Quaternion.Conjugate(Sweep(.5f));
        var adjust=Quaternion.Slerp(Quaternion.Identity,delta,4*u*(1-u));
        return new(p,Quaternion.Normalize(adjust*Sweep(u)));
    }

    Link EquippedPose()
    {
        if(Gun==Weapon.Dagger)return KnifePose();
        bool hand=Gun==Weapon.Pistol;
        float aim=Footwork.AimRaise(Aim);
        var rest=hand?Local(new(.159f,-.256f,.333f),-.162f,-.098f,-.072f):
                      Local(new(.163f,-.357f,.218f),-.103f,-.052f,-.021f);
        var sight=hand?Local(new(0,-.148f,.357f),0,0,0):
                       Local(new(0,-.256f,.207f));
        var run=hand?Local(new(.209f,-.309f,.282f),-.53f,-.208f,-.452f):
                     Local(new(.198f,-.337f,.225f),-.924f,.056f,-.396f);
        var held=Link.Mix(Link.Mix(rest,sight,aim),run,portMotion);
        if(Servicing)
        {
            float contact=Mechanism.Lever;
            var change=hand?Local(new(.18f,-.143f,.33f),-.391f,-.185f,-.72f):
                            Local(new(.232f,-.193f,.336f),-.312f,-.124f,-.713f);
            var catchBolt=hand?Local(new(.14f,-.158f,.342f),-.208f,-.068f,-.68f):
                               Local(new(.204f,-.194f,.371f),-.437f,-.045f,-.79f);
            held=Link.Mix(held,Link.Mix(change,catchBolt,contact),Mechanism.Present);
        }
        return held;
    }

    void KitPose(float dt)
    {
        bool knife=Gun==Weapon.Dagger,sidearm=Gun==Weapon.Pistol;
        float cycling=Cycle-delay;
        float stroke=sidearm?(Rounds==0?1:Smooth(0,.032f,cycling)*(1-Smooth(.035f,.095f,cycling))):
                 Smooth(.113f,.186f,cycling)*(1-Smooth(.207f,.306f,cycling));
        Mechanism=KitService.Sample(this,stroke);
        var eye=ToBody(Eye);
        var aim=Quaternion.CreateFromAxisAngle(UnitX,-Pitch*Rad);
        var pose=EquippedPose();
        var bore=pose.Shift+Transform(new Vector3(0,KitBore.Y,0),pose.Turn);
        var local=Transform(bore,aim);
        float length=local.Length();
        float limit=knife?.23f:KitBore.Z+.036f;
        var ray=Transform(local,Facing);
        float reach=field.Reach(Eye+ray,Forward,limit+.05f,knife?.03f:.048f);
        if(length>.001f && field.Reach(Eye,ray/length,length,.046f)<length-.003f)reach=0;
        Blocked=reach<limit;
        Obstruction=Approach(Obstruction,Blocked?1:0,dt*(Servicing?3.6f:Blocked?11:7));
        float blend=Ease(Math.Max(Obstruction,Math.Max(Mantle,evadeMotion)));
        var folded=knife?Local(new(.239f,-.384f,.211f),-1.335f,-.411f,-.417f):
                          sidearm?Local(new(.182f,-.317f,.273f),-.986f,.12f,-.494f):
                          Local(new(.218f,-.302f,.306f),-1.063f,.049f,-.488f);
        pose=Link.Mix(pose,folded,blend);
        float gait=BobAmount*Sway*(1-.9f*Aim)*(1-.71f*Mechanism.Present);
        float drift=BobAmount*(1-Aim);
        float step=MathF.Sin(Stride), foot=MathF.Cos(2*Stride);
        var offset=new Vector3((.014f+.029f*Run)*gait*step+lagYaw*.232f*drift,
            (.011f+.017f*Run)*gait*foot-.027f*Landing*Shake-lagPitch*.24f*drift+.016f*Kick,
            (.009f+.009f*Run)*gait*foot-.081f*Kick);
        offset+=UnitHands.Translation*HandWeight*.44f*(1-Mechanism.Present);
        var wave=Quaternion.CreateFromYawPitchRoll(lagYaw*drift+.036f*step*gait,
            lagPitch*drift-(sidearm?.157f:.095f)*Kick+.018f*gait*foot,
            .022f*gait*step-.054f*Kick-.102f*Slide);
        var hold=new Link(pose.Shift+offset,Quaternion.Normalize(pose.Turn*wave));
        var low=Local(new(.31f,-.786f,.147f),-.3f,1.1f,-.36f);
        hold=Link.Mix(low,hold,Ease(Held));
        Rifle=new Link(eye,aim).Attach(hold);
    }
}
