using System;
using System.Numerics;
using static System.MathF;

namespace Princeps.Transit;

// Local metres. Only the fitted Guard cabin enters this branch. The rear
// ramp, troop routes, authorised poses and PilotEye retain their old frames.
internal static class Companionway
{
    internal const int Treads=8;
    internal const float First=4.257f,Run=.291f,Rise=.1625f,Landing=Cabin.Floor+Treads*Rise;
    internal const float Foot=First-Run*.5f,Head=Foot+Treads*Run,Seat=7.412f;
    internal const float Lane=.649f,Prompt=Head+.034f;
    internal const float Front=3.758f;
    const float Header=5.195f,Beam=5.370f,Ceiling=6.028f,
        LintelEnd=4.558f,BeamEnd=4.782f,Nose=.014f;
    // Walk on the line through the tread centres. Weapon, shoulder and
    // downward probes strike the individual risers and treads below.
    internal static float Support(float z)=>Cabin.Floor+Rise*Math.Clamp((z-Foot)/Run,0,Treads);
    internal static float Surface(float z)=>Cabin.Floor+Rise*Math.Clamp(Floor((z-First+Nose)/Run)+1,0,Treads);

    static float Roof(float back)=>back<LintelEnd?Header:back<BeamEnd?Beam:Ceiling;
    internal static bool Standing(Vector3 p,float radius,float height)
    {
        if(!(radius>=0&&height>0&&p.Z+radius<=Seat))return false;
        if(Abs(p.X)+radius>Lane)return false;
        float crown=Max(Support(p.Z),p.Y)+height;
        // Check both ends of the capsule at the low lintel. The upper
        // landing is underneath the taller spine, before the brow.
        return crown<=Roof(p.Z-radius);
    }

    internal static bool Footing(Vector3 p,out float y)
    {
        y=Support(p.Z);
        return float.IsFinite(p.LengthSquared())&&p.Z<=Seat&&Abs(p.X)<Lane;
    }
    internal static bool Invite(Vector3 p,Vector3 forward,bool grounded)
        =>grounded&&p.Z>=Prompt&&p.Z<=Seat&&Abs(p.Y-Landing)<.026f&&
          Abs(p.X)<=.342f&&forward.Z>.36f;

    internal static float Reach(Vector3 eye,Vector3 axis,float range,float radius)
    {
        // Freefall asks for a short vertical cast from the top of the suit.
        // Cover the shoulders as well as the smaller radius of the head.
        // Leave ordinary sight, projectile and boom queries at their actual radius.
        const float widest=.438f;
        if(radius==.094f&&axis==Vector3.UnitY&&range<.17f&&eye.Z>=Front-widest)
            range=Min(range,Max(0,Roof(eye.Z-widest)-eye.Y-radius-.0015f));
        if(eye.Z+Max(0,axis.Z)*range+radius<Front)return range;
        float t=range;
        void Test(float l,float y,float z,float r,float top,float end)
        {
            t=Cabin.Box(eye,axis,new(l,y,z),new(r,top,end),radius,t);
        }
        Test(-2.78f,Cabin.Floor,Front,-.897f,6.38f,4.54f);
        Test(.897f,Cabin.Floor,Front,2.78f,6.38f,4.54f);
        Test(-.91f,Header,3.805f,.91f,6.38f,LintelEnd);
        Test(-.91f,Beam,LintelEnd,.91f,6.38f,BeamEnd);
        Test(-.89f,Ceiling,BeamEnd,.89f,6.42f,7.64f);
        // Stop the held gun and any third-person boom before the crew seat.
        Test(-1.27f,Cabin.Floor,Seat,1.27f,6.42f,7.754f);
        for(int side=-1;side<=1;side+=2)
        {
            float a=side<0?-1.36f:Lane,b=side<0?-Lane:1.36f;
            Test(a,Cabin.Floor,3.94f,b,5.54f,Seat);
            Test(a,5.54f,4.43f,b,6.38f,Seat);
        }
        float start=First-Nose;
        if(eye.Y+Min(0,axis.Y)*t-radius>Landing+.005f||eye.Z+Max(0,axis.Z)*t+radius<start)return t;
        for(int j=0;j<Treads;j++)
        {
            float z=start+j*Run;
            Test(-.74f,Cabin.Floor,z,.74f,Cabin.Floor+(j+1)*Rise+.003f,
                j==Treads-1?Seat:z+Run);
        }
        return t;
    }
}
