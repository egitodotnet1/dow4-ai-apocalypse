using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static Princeps.Field.KitService;

namespace Princeps.Field;

public sealed partial class OriginPose
{
    static Link At(float x,float y,float z,float yaw,float pitch,float roll)=>
        new(new(x,y,z),Quaternion.CreateFromYawPitchRoll(yaw,pitch,roll));

    static Link Arc(Link a,Link b,float amount,Vector3 offset)
    {
        var grip=Link.Mix(a,b,amount);
        return grip with{Shift=grip.Shift+offset*(4*amount*(1-amount))};
    }

    // Hand anchors are expressed in the same metre scale as the unmodified
    // mesh. A reload is driven by the loose box transform, never a time delay.
    void Hands(Runner r)
    {
        bool pistol=r.Gun==Weapon.Pistol;
        var g=r.Rifle;
        if(r.Gun==Weapon.Dagger)
        {
            KnifeHands(r);
            return;
        }
        float fire=Smooth(0,.52f,r.Kick);
        var firing=pistol?At(.007f,.0005f,-.079f,-.335f,-1.51f,.033f):
                          At(.002f,-.001f,-.084f,-.322f,-1.496f,.021f);
        Arm(true,g.Attach(firing),1.024f,.177f+.22f*fire,.716f);
        var cradle=pistol?At(-.027f,-.002f,-.108f,.113f,-1.482f,-.019f):
                          At(-.065f,.085f,.215f,-.015f,-1.341f,.424f);
        var pose=r.Mechanism;
        var grip=pistol?At(-.021f,.003f,.036f,.178f,-1.573f,.016f):
                        At(-.036f,.024f,.038f,.222f,-1.56f,.031f);
        var grab=pose.Box.Attach(grip);
        var lever=pistol?At(-.035f,.082f,-.055f,.242f,-1.655f,-.329f):
                         At(-.029f,.101f,-.149f,.255f,-1.686f,-.387f);
        lever=lever with {Shift=lever.Shift-UnitZ*pose.Travel*(pistol?.043f:.054f)};
        float contact=pose.Grip,pull=pose.Lever;
        var select=Arc(cradle,grab,contact,new(-.026f,-.048f,.006f));
        select=Arc(select,lever,pull,new(-.068f,-.013f,.047f));
        float wrap=.98f-.18f*contact-.25f*pull;
        // Roll the back of the glove into view. Keep the thumb out on
        // the near side, then flex around the magazine or bolt on approach.
        var rest=pistol?new Vector3(1.226f,.941f,.331f):new Vector3(1.228f,1.014f,.311f);
        var curl=Lerp(rest,new Vector3(wrap,wrap*.89f,.95f),Math.Max(contact,pull));
        Arm(false,g.Attach(select),curl.X,curl.Y,curl.Z);
    }

    static Quaternion FrameOf(Vector3 forward,Vector3 up)
    {
        var z=Normalize(forward);
        var x=Normalize(Cross(up,z));var y=Cross(z,x);
        return Quaternion.CreateFromRotationMatrix(new(x.X,x.Y,x.Z,0,y.X,y.Y,y.Z,0,z.X,z.Y,z.Z,0,0,0,0,1));
    }
    static readonly Quaternion OpenPalm=FrameOf(new(.57f,.337f,.751f),new(-.38f,.612f,-.636f))*
        Quaternion.Conjugate(FrameOf(new(-.49f,-.871f,0),new(-.87f,.49f,-.03f)));

    void KnifeHands(Runner r)
    {
        float a=Smooth(0,.29f,r.CutPhase)*(1-Smooth(.49f,1,r.CutPhase));
        var grip=At(-.069f,-.018f,-.005f,0,0,1.431f);
        Arm(true,r.Rifle.Attach(grip),.875f,.827f,.956f);
        float gait=r.Sway*r.BobAmount;
        float drift=MathF.Sin(r.Stride+.74f)*gait;
        var raised=At(-.212f,-.253f,.264f,.784f,-1.303f,-.08f);
        raised=raised with {Turn=OpenPalm};
        var braced=raised with {Shift=new(-.25f,-.306f,.258f)};
        var relaxed=At(-.235f,-.563f,.163f,.118f,-.352f,.101f);
        var at=Link.Mix(raised,braced,Math.Max(a,.81f*r.Run));
        var p=at.Shift+new Vector3(-.014f*drift,.023f*drift-.027f*r.Landing,.023f*drift);
        at=at with {Shift=p};
        var reach=new Link(r.ToBody(r.Eye),Quaternion.CreateFromAxisAngle(UnitX,-r.Pitch*Runner.Rad));
        Arm(false,reach.Attach(Link.Mix(relaxed,at,Smooth(0,1,r.Held))),.383f+.321f*a,.216f+.3f*a,.29f);
    }
}
