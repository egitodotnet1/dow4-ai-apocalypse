using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// First-person rendering poses. Only the battle simulation resolves a target, weapon and hit.
public readonly record struct Duel(Link Left,Link Right,Vector3 LeftWrist,Vector3 RightWrist)
{
    public const float Cut=.735f,Shot=.39f;
    public static Vector3 Wrist(bool sword)=>sword?new(-.068f,-.093f,-.018f):new(.054f,-.035f,-.098f);
    public static Vector3 Tip(bool sword)=>sword?new Vector3(0,0,1.585f):Paired.Nozzle;
    public static Vector3 GripPoint(Link hand,Vector3 point)=>hand.Apply(point*Paired.Scale);
    static float Ease(float f)
    {
        float x=Math.Clamp(f,0,1);
        return x*x*(3-2*x);
    }
    static Quaternion Turn(float yaw,float pitch,float roll)=>
        Quaternion.CreateFromYawPitchRoll(yaw*Runner.Rad,pitch*Runner.Rad,roll*Runner.Rad);
    static Link Pose(float x,float y,float z,float a,float b,float c)=>new(new(x,y,z),Turn(a,b,c));

    public static Duel At(float aim,float held,float sprint,float motion,float stride,float age,float cut,float shot,float tuck)
    {
        float stroke=cut>=0 && cut<Cut?cut/Cut:1;
        float arc=Ease(stroke/.205f)*(1-Ease((stroke-.55f)/.45f));
        float u=Ease(aim)*(1-arc);
        float low=Ease(1-held);
        float breath=(1-u)*motion;
        float sway=.015f*MathF.Sin(stride)*breath;
        float drop=.012f*MathF.Cos(2*stride)*breath+.003f*MathF.Sin(2.1f*age)*(1-u);
        var sword=Pose(-.369f+sway,-.339f+drop,.504f,-9,-47,66);
        var bolt=Pose(.303f+sway,-.347f+drop,.491f,-8,-6,-6);
        float rush=Ease(sprint)*(1-u);
        sword=Link.Mix(sword,Pose(-.469f+sway,-.407f-drop,.499f,-24,-30,77),rush);
        bolt=Link.Mix(bolt,Pose(.335f-sway,-.452f+drop,.446f,-43,-7,17),rush);
        sword=Link.Mix(sword,Pose(-.438f,-.521f,.435f,-14,-9,72),u);
        // The open sights are just below the aiming mark.
        bolt=Link.Mix(bolt,Pose(-.001f,-.272f,.49f,0,-.22f,0),u);
        if(stroke<1)
        {
            var wind=Pose(-.493f,-.065f,.447f,-31,-62,49);
            var hit=Pose(-.165f,-.142f,.725f,13,-13,48);
            var end=Pose(.16f,-.354f,.617f,56,34,71);
            if(stroke<.205f) sword=Link.Mix(sword,wind,Ease(stroke/.205f));
            else if(stroke<.515f)
            {
                float a=Ease((stroke-.205f)/.31f);
                sword=Link.Mix(Link.Mix(wind,hit,a),Link.Mix(hit,end,a),a);
            }
            else sword=Link.Mix(end,sword,Ease((stroke-.515f)/.485f));
            bolt=Link.Mix(bolt,Pose(.387f,-.572f,.361f,23,31,-34),arc);
        }
        if(shot>=0 && shot<Shot)
        {
            float kick=Ease(shot/.042f)*(1-Ease((shot-.042f)/.287f));
            bolt=new(bolt.Shift+new Vector3(0,.023f,-.078f)*kick,bolt.Turn*Turn(1.8f*kick,-10*kick,-3*kick));
        }
        float block=Ease(tuck);
        bolt=Link.Mix(bolt,Pose(.312f,-.325f,.324f,-38,39,8),block);
        sword=Link.Mix(sword,Pose(-.35f,-.35f,.367f,-37,-66,59),block);
        sword=Link.Mix(sword,Pose(-.513f,-.865f,.22f,-20,50,-35),low);
        bolt=Link.Mix(bolt,Pose(.455f,-.835f,.207f,31,63,-21),low);
        return new(sword,bolt,GripPoint(sword,Wrist(true)),GripPoint(bolt,Wrist(false)));
    }
}
