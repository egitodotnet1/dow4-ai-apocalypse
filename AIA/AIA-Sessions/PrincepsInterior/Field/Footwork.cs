// Generated in PrincepsInterior from the private metric and curve exports.
// The controller uses this compile-time copy. No installed reference game,
// recording or separate profile file is required on a player's computer.
using System;

namespace Princeps.Field
{
    public static class Footwork
    {
        public const string Numbers="d0c71680eccc717646dc02d06e2f29ef5539c3416078e807a378725a9bd2b86b";
        public const string Curves="3eca73e8a0d66fe1d91b5ce203d1e2f5719cbb908173abb102f0704576734189";
        public const float Walk=6f;
        public const float Sprint=8f;
        public const float Slow=3.5f;
        public const float Crouch=2.5f;
        public const float Slide=8f;
        public const float AimScale=0.75f;
        public const float Acceleration=20f;
        public const float MaxAcceleration=40f;
        public const float AirControl=0.300000012f;
        public const float BrakingFriction=1f;
        public const float GravityScale=1.5f;
        public const float Launch=5.6f;
        public const float Hold=0.150000006f;
        public const float Step=0.6f;
        public const float FloorAngle=51f;
        public const float Radius=0.4f;
        public const float CrouchEye=0.85f;
        public const float JumpCost=20f;
        public const float ExtraCost=40f;
        public const float SlideCost=20f;
        public const float DashLength=5f;
        public const float DashDuration=0.200000003f;
        public const float DashCost=60f;
        public const float BaseDashLength=4f;
        public const float BaseDashDuration=0.25f;
        public const float DashWindow=0.2f;
        public const float SprintCost=6f;
        public const float StaminaMin=-50f;
        public const float Recharge=50f;
        public const float Delay=1.39999998f;
        public const float AimSensitivity=1f;
        public const float MouseSensitivity=50f;
        public const float HorizontalFov=120f;
        public const float VerticalFov169=88.5071555f;
        public const float AimTime=0.2f;
        public const float CarryTime=0.333333333f;
        public const float LongGunSeat=1.7f;
        public const float LongGunReady=2.16666667f;
        public const float HipX=0.685188703f;
        public const float HipY=0.571763353f;
        public const float RunX=0.586455167f;
        public const float RunY=0.782300141f;
        public const bool DashOnGround=true;
        public const bool ToggleCrouch=true;
        public const bool ToggleAim=false;
        public const bool ToggleSprint=false;
        public const int Jumps=2;
        static readonly float[] sprintX={0f,0.1077476f,0.3209979f,0.5883787f,0.8557594f,0.9806311f,1f};
        static readonly float[] sprintY={0f,0.1449123f,0.2343799f,0.3338234f,0.4147853f,0.5362281f,0.6207078f,0.641237f,0.8281004f,0.9510133f,1f};
        static readonly float[] aimX={0f,0.1173576f,0.3704844f,0.3964193f,0.5894546f,0.716399f,1f};
        static readonly float[] aimY={0f,0.1645627f,0.5407274f,0.5507965f,0.8253682f,0.9126841f,1f};

        // The fitted curve passes through each recorded frame. Harmonic
        // tangents avoid overshoot through a slow or repeated video sample.
        static float Tangent(float a,float b) => a*b>0?2*a*b/(a+b):0;
        static float Sample(float[] p,float phase)
        {
            if(phase<=0 || float.IsNaN(phase))return 0;
            if(phase>=1)return 1;
            float s=phase*(p.Length-1);
            int i=Math.Min((int)s,p.Length-2);
            float a=p[i],b=p[i+1],d=b-a;
            float m=i==0?0:Tangent(a-p[i-1],d);
            float n=i+2>=p.Length?0:Tangent(d,p[i+2]-b);
            float t=s-i;
            return a+t*(m+t*(3*d-2*m-n+t*(m+n-2*d)));
        }
        public static float CarryAcross(float t)=>Sample(sprintX,t*(sprintY.Length-1)/(sprintX.Length-1));
        public static float CarryDown(float t)=>Sample(sprintY,t);
        public static float AimAcross(float t)=>Sample(aimX,t);
        public static float AimUp(float t)=>Sample(aimY,t);
        public static float AimRaise(float t)=>(AimAcross(t)+AimUp(t))*.5f;
    }
}
