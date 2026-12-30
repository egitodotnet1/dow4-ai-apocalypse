using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class Suit
{
    public readonly Model Source;
    public readonly Link[] Pose=new Link[136];
    readonly Vector3[] rest;
    public float RightReach,LeftReach;
    public float RightPlant,LeftPlant;
    public Suit(Model source)
    {
        Source=source;
        rest=source.Pivot;
        Array.Fill(Pose,Link.Neutral);
    }

    static Quaternion Arc(Vector3 a,Vector3 b)
    {
        a=Normalize(a); b=Normalize(b);
        Vector3 axis=Cross(a,b);
        float d=Math.Clamp(Dot(a,b),-1f,1f);
        if(d<-.99995f) return Quaternion.CreateFromAxisAngle(Normalize(Cross(a,MathF.Abs(a.X)<.8f?UnitX:UnitY)),MathF.PI);
        return Quaternion.Normalize(new Quaternion(axis,1+d));
    }

    float Chain(int baseId,int middle,int end,Vector3 shoulder,Vector3 target,Vector3 pole,Quaternion turn)
    {
        Vector3 first=rest[middle]-rest[baseId],second=rest[end]-rest[middle];
        float a=first.Length(),b=second.Length();
        var d=target-shoulder;
        float reach=d.Length();
        float span=Math.Clamp(reach,MathF.Abs(a-b)+.0005f,a+b-.0001f);
        var along=reach>.00001f ? d/reach:-UnitY;
        var side=pole-along*Dot(along,pole);
        if(side.LengthSquared()<1e-6f) side=Cross(along,MathF.Abs(along.X)<.8f?UnitX:UnitY);
        float x=(a*a-b*b+span*span)/(2*span);
        Vector3 bend=shoulder+x*along+MathF.Sqrt(Math.Max(0,a*a-x*x))*Normalize(side);
        var tip=shoulder+span*along;
        Pose[baseId]=Link.Place(rest[baseId],shoulder,Arc(first,bend-shoulder));
        Pose[middle]=Link.Place(rest[middle],bend,Arc(second,tip-bend));
        Pose[end]=Link.Place(rest[end],tip,turn);
        return Distance(target,tip);
    }

    void Leg(Runner r,bool right)
    {
        int thigh=right?106:117,shin=right?109:120,foot=right?111:122;
        float sign=right?1:-1;
        float phase=r.Stride+(right?0:MathF.PI);
        float swing=MathF.Sin(phase),plant=Math.Max(0,MathF.Cos(phase));
        Vector3 axis=Transform(r.Speed,Quaternion.Conjugate(r.Facing));
        if(axis.LengthSquared()>.0001f) axis=Normalize(axis);
        var ankle=rest[foot]+axis*(swing*r.Sway*(.268f+.062f*r.Run-.07f*r.Crouch));
        ankle+=new Vector3(.035f*sign*r.Crouch,plant*plant*r.Sway*(.098f+.065f*r.Run),-.046f*sign*r.Crouch);
        float leap=Math.Min(1,r.Lift*2.2f);
        ankle+=new Vector3(0,leap*(right?.20f:.09f),leap*(right?.04f:-.19f));
        var turn=Quaternion.CreateFromYawPitchRoll(.09f*sign,-.16f*r.Sway*plant*swing+.26f*leap,0);
        var pole=new Vector3(sign*(.16f+.59f*r.Crouch),.025f,1);
        r.StepPose(right,rest[foot],axis,ref ankle,ref pole,ref turn);
        float gap=Chain(thigh,shin,foot,Pose[105].Apply(rest[thigh]),ankle,pole,turn);
        Pose[foot+1]=Pose[foot];
        if(right) RightPlant=gap; else LeftPlant=gap;
    }

    static (Vector3 position,Quaternion rotation) Grip(Runner r,bool right)
    {
        // The X axis runs across the gun, Y up and Z toward the muzzle.
        // Point the knuckles forward around the grip. The trigger finger is
        // above its neighbours, the heel is behind the grip.
        var grip=right?Quaternion.CreateFromYawPitchRoll(-.112f,-1.285f,.025f)
                       :ShoulderGrip.Cradle;
        if(right && r.Gun==Weapon.Sniper)
            grip=Quaternion.CreateFromYawPitchRoll(-.082f,-1.302f,.041f);
        var lift=right?r.Gun switch {
            Weapon.Sniper=>new Vector3(.049f,-.0033f,-.1037f),
            Weapon.Lasgun=>new Vector3(.052f,-.012f,-.066f),
            Weapon.Plasma=>new Vector3(.049f,-.013f,-.072f),
            _=>new Vector3(.052f,-.010f,-.073f)
        }:ShoulderGrip.Fore(r.Gun);
        if(!right && r.Gun==Weapon.Sniper)
        {
            lift=ShoulderGrip.CradlePoint;
            grip=ShoulderGrip.Guard;
        }
        var desired=lift;
        float loading=MathF.Sin(MathF.PI*r.ServicePose);
        if(!right && r.Gun==Weapon.Sniper && r.Servicing)
        {
            var cycle=r.ActionParts;
            desired=cycle.Left;
            float weight=Math.Min(1,cycle.Attend+cycle.Pull);
            var hold=Quaternion.Slerp(cycle.Magazine.Turn*ShoulderGrip.BoxSide,ShoulderGrip.Lever,
                weight>0?cycle.Pull/weight:0);
            grip=Quaternion.Slerp(grip,hold,weight);
        }
        else if(!right && r.Gun is (Weapon.Lasgun or Weapon.Plasma) && r.Servicing)
        {
            var swap=r.CellPose;
            desired=swap.Hand;
            grip=Quaternion.Slerp(grip,swap.Cell.Turn*ShoulderGrip.Pocket,swap.Touch);
        }
        else if(!right) desired=Lerp(desired,new Vector3(-.067f,-.127f,.051f),loading);
        if(!right)
        {
            // Slide back along the fore-end for overhead shots. Keep the mag and lever contacts fixed.
            float sky=Math.Clamp((r.Pitch-31)/50,0,1);
            float working=r.Gun==Weapon.Sniper?r.ActionParts.Raise:
                r.Gun is Weapon.Plasma or Weapon.Lasgun?r.CellPose.Show:loading;
            float slide=r.Gun==Weapon.Sniper?.086f+.035f*sky*sky:.063f+.019f*sky*sky;
            float low=Math.Clamp((-r.Pitch-42)/33,0,1);
            float back=r.Gun==Weapon.Sniper?.093f*low*low*(3-2*low)*(1-r.Crouch):0;
            desired.Z-=(slide*sky+back)*(1-working);
        }
        return (desired,grip);
    }

    const float ShoulderTravel=.067f;
    float Length(int id)=>Distance(rest[id],rest[id+1])+Distance(rest[id+1],rest[id+2])-.002f;

    // Pull the receiver inside the reach of both measured arms, before deriving
    // the barrel or solving the elbows. For iron sights allow motion only along
    // the line of sight, preserving the eye, sight and target in one plane.
    internal Vector3 FitGrip(Runner r,Vector3 pivot,Quaternion turn,Quaternion aim)
    {
        if(r.Held<.52f || r.Gun is not (Weapon.Sniper or Weapon.Plasma or Weapon.Lasgun))return pivot;
        Spine(r);
        var left=Pose[3].Apply(rest[38])-Transform(Grip(r,false).position,turn);
        var right=Pose[3].Apply(rest[10])-Transform(Grip(r,true).position,turn);
        float a=Length(38)+ShoulderTravel,b=Length(10)+ShoulderTravel;
        float lockOn=r.Gun==Weapon.Sniper?0:Footwork.AimRaise(r.Aim);
        Vector3 axis=Transform(UnitZ,aim);
        var held=pivot;
        for(int i=0;i<3;i++)
        {
            var at=held;
            held=Inside(held,left,a,axis,lockOn);
            held=Inside(held,right,b,axis,lockOn);
            if(DistanceSquared(held,at)<1e-10f)break;
        }
        float grasp=Math.Clamp((r.Held-.52f)/.48f,0,1);
        return Lerp(pivot,held,grasp*grasp*(3-2*grasp)*(1-r.Plant));
    }

    static Vector3 Inside(Vector3 from,Vector3 centre,float reach,Vector3 axis,float lockOn)
    {
        var arm=from-centre;
        float squared=arm.LengthSquared();
        if(squared<=reach*reach)return from;
        var nearest=centre+arm*(reach/MathF.Sqrt(squared));
        if(lockOn<=0)return nearest;
        float along=Dot(arm,axis);
        float span=MathF.Sqrt(Math.Max(0,reach*reach-squared+along*along));
        var lined=from+axis*(Math.Clamp(along,-span,span)-along);
        return Lerp(nearest,lined,lockOn);
    }

    void Arm(Runner r,bool right)
    {
        int shoulder=right?10:38,elbow=shoulder+1,wrist=elbow+1;
        float side=right?1:-1, at=r.Held;
        var joint=Pose[3].Apply(rest[shoulder]);
        // Let the loose hands counter the legs, settle independently at idle, and catch the landing.
        float swing=-side*MathF.Sin(r.Stride)*r.Sway;
        float breathe=MathF.Sin(r.Age*1.72f+side*.57f)*r.BobAmount;
        float high=Math.Clamp(r.Lift*1.82f,0,1);
        float toward=Math.Max(0,swing);
        var free=joint+new Vector3(-side*(.038f+.021f*toward-.037f*high),
             -.424f+r.Crouch*.13f+.0045f*breathe+.018f*side+.073f*toward+.079f*high-.026f*r.Landing+.041f*r.Run,
             .194f+.017f*side+.167f*swing+.049f*high+.006f*breathe);
        var restTurn=Quaternion.CreateFromYawPitchRoll(-side*(.264f+.071f*toward),
             -.29f-.12f*toward+.024f*breathe+.034f*side-.14f*high,
             -side*(.267f+.078f*swing+.062f*high));
        var rifle=r.Rifle;
        var (offset,grip)=Grip(r,right);
        var desired=rifle.Apply(offset);
        var target=Lerp(free,desired,at);
        float length=Length(shoulder);
        var gripTurn=Quaternion.Slerp(restTurn,rifle.Turn*grip,at);
        if(!right && r.Plant>0)
        {
            var reach=r.LeftPlantTarget-joint;
            float span=reach.Length();
            if(span>.001f)
            {
                var palm=joint+reach*(Math.Min(length+.055f,span)/span);
                target=Lerp(target,palm,r.Plant);
            }
            gripTurn=Quaternion.Slerp(gripTurn,Quaternion.CreateFromYawPitchRoll(.185f,-.93f,1.44f),r.Plant);
        }
        float extra=Math.Clamp(Distance(joint,target)-length,0,ShoulderTravel);
        if(extra>0) joint+=Normalize(target-joint)*extra;
        var pole=new Vector3(.45f*side,-1,-.76f);
        if(!right)
        {
            // Guide the elbow under the line of sight when crouching and
            // around the receiver when looking up. Keep the wrist pinned.
            float up=Math.Clamp((r.Pitch-14)/45,0,1);
            float weight=Math.Max(up*up*(3-2*up),.86f*r.Crouch);
            var frame=Quaternion.CreateFromAxisAngle(UnitX,-Math.Clamp(r.Pitch,0,84)*Runner.Rad);
            var restPole=Transform(new Vector3(-.69f,-1,.18f),frame);
            pole=Lerp(pole,restPole,r.Held*weight*(1-r.Plant));
            float low=Math.Clamp((-r.Pitch-46)/31,0,1);
            pole=Lerp(pole,new Vector3(-1.35f,-.6f,-.96f),low*low*(3-2*low)*r.Held*(1-r.Plant));
        }
        float gap=Chain(shoulder,elbow,wrist,joint,target,pole,gripTurn);
        if(right) RightReach=gap; else LeftReach=gap;
    }

    // Grip angles in radians, proximal to distal. The three physical contacts
    // have different support radii. Keep the index independent from its neighbours.
    static Vector3 ExitusHold(int finger,float box,float lever)
    {
        var front=finger switch {
            0=>new Vector3(.031f,.52f,.71f),
            1=>new Vector3(.045f,.85f,.53f),
            2=>new Vector3(.035f,.77f,.63f),
            3=>new Vector3(.041f,.31f,.79f),
            _=>new Vector3(1.29f,-.13f,-.34f)
        };
        var magazine=finger switch {
            0=>new Vector3(.37f,-.22f,.90f),
            1=>new Vector3(.328f,-.009f,.975f),
            2=>new Vector3(.334f,-.197f,.924f),
            3=>new Vector3(.245f,-.201f,.07f),
            _=>new Vector3(2.62f,-.93f,-.87f)
        };
        var handle=finger switch {
            0=>new Vector3(.33f,1.04f,.55f),
            1=>new Vector3(.19f,.86f,.32f),
            2=>new Vector3(.27f,.95f,.63f),
            3=>new Vector3(.48f,1.12f,.69f),
            _=>new Vector3(.26f,.24f,.11f)
        };
        return front+(magazine-front)*box+(handle-front)*lever;
    }

    void Fingers(Runner r,bool right,float hold=0)
    {
        int root=right?Model.RightPalm:Model.LeftPalm;
        var hand=Pose[right?12:40];
        Pose[root]=Pose[root+1]=hand;
        float close=right?r.Held:r.Held*(1-.62f*MathF.Sin(MathF.PI*r.ServicePose))*(1-r.Plant);
        if(!right && r.Gun==Weapon.Sniper && r.Servicing)
        {
            var cycle=r.ActionParts;
            close=Math.Max(close,Math.Min(1,cycle.Attend+cycle.Pull)*r.Held);
        }
        if(!right && r.Gun is (Weapon.Lasgun or Weapon.Plasma) && r.Servicing)
            close=Math.Max(close,.96f*r.CellPose.Touch*r.Held);
        close=Math.Max(close,hold);
        float side=right?1:-1;
        for(int finger=0;finger<5;finger++)
        {
            var link=hand;
            for(int n=0;n<3;n++)
            {
                int id=root+2+finger*3+n;
                float relax=.032f*MathF.Sin(r.Age*1.72f+finger*.43f+side*.67f)*r.BobAmount;
                float baseCurl=finger==4?(n==0?-.22f:.166f):
                    (n==0?.141f:n==1?.236f:.096f)+.036f*finger+relax+.065f*r.Run;
                if(!right && r.Plant>0) baseCurl*=1-.90f*r.Plant;
                float armed=finger==4?(n==0?-.43f:.38f):
                    right && finger==0 && hold==0 ? (.115f+Math.Max(0,r.Kick)*.37f):
                    n==0?.52f:n==1?.68f:.33f;
                bool exitus=right && hold==0 && r.Gun==Weapon.Sniper;
                if(exitus)
                {
                    // Complement the sloped Exitus grip. Keep the index within the guard.
                    var bend=finger switch {
                        0=>new Vector3(.380f+Math.Clamp(r.Kick,0,1)*.103f,.233f,.512f),
                        1=>new Vector3(.782f,.674f,.105f),
                        2=>new Vector3(.907f,.514f,.105f),
                        3=>new Vector3(.749f,.576f,.150f),
                        _=>new Vector3(.941f,-.047f,-.619f)
                    };
                    armed=n==0?bend.X:n==1?bend.Y:bend.Z;
                }
                else if(right && hold==0)
                {
                    armed=finger switch {
                        0=>n==0?.108f+Math.Max(0,r.Kick)*.18f:n==1?.702f:.787f,
                        4=>n==0?1.875f:n==1?-.262f:-.861f,
                        _=>n==0?.713f+.021f*finger:n==1?.956f:.51f
                    };
                }
                if(!right && hold==0)
                {
                    float seat=r.Servicing?(r.Gun==Weapon.Sniper?r.ActionParts.Attend:r.CellPose.Touch):0;
                    float open=n==0?.198f+.037f*finger:n==1?.98f:.704f;
                    float cup=n==0?.51f:n==1?.79f:.6f;
                    armed=finger==4?(n==0?1.58f:n==1?.024f:-.57f):open+(cup-open)*seat;
                    if(r.Gun==Weapon.Sniper)
                    {
                        var grasp=ExitusHold(finger,seat,r.Servicing?r.ActionParts.Pull:0);
                        armed=n==0?grasp.X:n==1?grasp.Y:grasp.Z;
                    }
                }
                // The closed grip on the common glove needs extra knuckle curl
                // to seat the palm on a 33 mm handle. Trigger poses stay separate.
                if(hold>0) armed=finger==4?(n==0?1.26f:n==1?.52f:-.21f):
                    n==0?.691f-.042f*finger:n==1?.74f-.055f*finger:.36f;
                float curl=baseCurl+(armed-baseCurl)*close;
                var rotation=Quaternion.CreateFromAxisAngle(UnitZ,-side*curl);
                if(n==0 && finger<4)
                    rotation*=Quaternion.CreateFromAxisAngle(UnitX,(1-close)*(.022f-.029f*finger));
                if(n==0 && exitus)
                {
                    float spread=finger switch {0=>-.385f,1=>-.159f,2=>-.137f,3=>-.12f,_=>.488f};
                    rotation*=Quaternion.CreateFromAxisAngle(UnitX,spread*close);
                }
                else if(right && finger==0 && n==0 && hold==0)
                    rotation*=Quaternion.CreateFromAxisAngle(UnitX,-.548f*close);
                else if(finger==4 && n==0)
                {
                    float sweep=hold>0?.24f:right?1.024f:.515f;
                    if(!right && hold==0 && r.Gun==Weapon.Sniper)
                        sweep=.56f+(r.Servicing?.48f*r.ActionParts.Pull-.045f*r.ActionParts.Attend:0);
                    rotation*=Quaternion.CreateFromAxisAngle(UnitX,sweep*close);
                }
                link=link.Attach(Link.Place(rest[id],rest[id],rotation));
                Pose[id]=link;
            }
        }
    }
    void Spine(Runner r)
    {
        float stride=MathF.Sin(r.Stride);
        float raise=(1-MathF.Cos(r.Stride*2))*.014f;
        float walk=r.Sway;
        float lean=.085f+.325f*r.Crouch+.12f*r.Run+.44f*r.Plant;
        // Turn the support shoulder into the stock. Both arms inherit
        // this rotation and retain their measured lengths.
        float twist=.396f*r.Held+walk*stride*.075f;
        Vector3 drop=new(.043f*stride*walk,-.058f-(.424f+(r.DuckDepth-.52f)*1.04f)*r.Crouch-.065f*r.Slide-.039f*r.Landing-raise*walk-.16f*r.Plant,
                         -.04f-.112f*r.Crouch);
        // Let the upper body lean left of the eye as the head comes
        // over the sights. Keep the trigger elbow flexed behind the wrist.
        float down=Math.Clamp((-r.Pitch-66)/18,0,1);
        drop.X-=.048f*down*down*(3-2*down)*r.Held;
        float weight=r.UnitHands.Mix*r.Sway*(1-r.Crouch);
        drop+=weight*(r.UnitHands.Torso*new Vector3(.79f,.59f,.65f)-new Vector3(.032f*stride,0,0));
        Pose[105]=Link.Place(rest[105],rest[105]+drop,
                        Quaternion.CreateFromYawPitchRoll(-stride*.118f*walk,0,0));
        Pose[1]=Link.Place(rest[1],Pose[105].Apply(rest[1]),Quaternion.CreateFromYawPitchRoll(.34f*twist,lean*.38f,0));
        Pose[2]=Link.Place(rest[2],Pose[1].Apply(rest[2]),Quaternion.CreateFromYawPitchRoll(twist*.63f,lean*.75f,0));
        float aim=-r.Pitch*Runner.Rad*r.Held;
        // Raise the support shoulder along with the barrel on high targets.
        // Keep the eyes fixed and let the elbow flex instead of crossing the sight line.
        float bank=Math.Clamp((r.Pitch-20)/53,0,1);
        float cant=.186f*bank*bank*(3-2*bank)*(1-r.Aim)*(1-r.Run);
        var thorax=Quaternion.CreateFromYawPitchRoll(twist,lean+aim*.38f,-(.056f+cant)*r.Held-.031f*walk*stride);
        Pose[3]=Link.Place(rest[3],Pose[2].Apply(rest[3])+UnitZ*(.103f+.042f*r.Crouch)*r.Held,thorax);
    }

    public void Animate(Runner r)
    {
        Spine(r);
        Pose[5]=Link.Place(rest[5],Pose[3].Apply(rest[5]),Quaternion.CreateFromAxisAngle(UnitX,-r.Pitch*Runner.Rad*.68f));
        Pose[Model.Trigger]=Pose[Model.Sling]=r.Rifle;
        Leg(r,false); Leg(r,true);
        if(r.OriginKit)return;
        Arm(r,false); Arm(r,true);
        if(Source.Fingers) { Fingers(r,true);Fingers(r,false); }
    }

    public Vector3 Point(int i)
    {
        var m=Source.Mesh[i];
        Vector3 xyz=Zero;
        for(int j=0;j<4;j++) if(m.Weights[j]>0) xyz+=m.Weights[j]*Pose[m.Bones[j]].Apply(m.Point);
        return xyz;
    }
}
