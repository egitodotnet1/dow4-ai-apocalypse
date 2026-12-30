using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public interface IField
{
    bool Ground(Vector3 probe, out float height);
    float Reach(Vector3 origin,Vector3 unit,float max,float radius);
}

public readonly record struct Input(float Side=0,float Ahead=0,float Yaw=0,float Pitch=0,
    bool Sprint=false,bool Low=false,bool Jump=false,bool Mode=false,bool Draw=false,
    bool Shoot=false,bool Aim=false,bool Reload=false,bool JumpHeld=false,bool Dash=false,bool Slow=false,int Wheel=0,int Choose=0);

public readonly record struct Shot(Vector3 From,Vector3 Direction,Vector3 End,int Sequence);
public readonly record struct Lens(Vector3 Position,Quaternion Rotation,float Fov,bool Shoulder);

// All positions in this type are metres. Scene queries stay outside decorative sway and recoil.
public sealed partial class Runner
{
    public const float Rad=MathF.PI/180;
    public const float Interval=1f/120;
    public const float Gravity=9.8f*Footwork.GravityScale;
    public const float Launch=Footwork.Launch;
    public const float Range=650;
    public const int Capacity=5;
    public ReloadPlan CyclePlan=>OriginKit?KitService.Plan(Gun,emptyStart):ReloadPlan.For(Gun);
    public float ReloadDuration=>CyclePlan.Seconds;
    readonly IField field;
    double accumulator;
    float vertical,buffer,loaded,delay,modeBlend;
    float trigger;
    Vector3 climbPress;
    float kickSpeed,lagYaw,lagPitch;
    float impact,slideLean,lateralLean;
    public Vector3 Foot {get;private set;}
    public Vector3 Speed {get;private set;}
    public float Heading {get;private set;}
    public float Pitch {get;private set;}
    public float Floor {get;private set;}
    public float Crouch {get;private set;}
    public float Sway {get;private set;}
    public float Stride {get;private set;}
    public float Odometer {get;private set;}
    public float Lift => Math.Max(0,Foot.Y-Floor);
    public bool Grounded {get;private set;}=true;
    public bool Shoulder {get;private set;}
    internal void FirstPerson()
    {
        Shoulder=false;
        modeBlend=0;
    }
    public bool Equipped {get;private set;}=true;
    public float Aim {get;private set;}
    public float Run {get;private set;}
    public float Held {get;private set;}=1;
    public float Kick {get;private set;}
    public float Landing {get;private set;}
    public float Obstruction {get;private set;}
    public float Flash {get;private set;}
    // Pose, counter and local sound share one clock, including the fraction
    // of a fixed tick already visible to the player at high refresh rates.
    public float Reload=>loaded<=0?0:Math.Clamp(1-(loaded-(float)accumulator)/ReloadDuration,0,1);
    public bool Loading=>loaded>0;

    // A holster cancels gameplay immediately. Let the hand, loose magazine and
    // receiver finish moving down together, even on a quick second press of F.
    // The old visual phase must never advance ammunition or emit another cue.
    float lowering;
    public float ServicePose=>Loading?Reload:lowering;
    public bool Servicing=>Loading || lowering>0;
    public bool Blocked {get;private set;}
    public float Age {get;private set;}
    public int Shots {get;private set;}
    public int Rounds {get;private set;}=Capacity;
    public Weapon Gun {get;private set;}=Weapon.Sniper;
    public int Magazine=>Gun switch { Weapon.Lasgun=>30, Weapon.Plasma=>10, Weapon.Bolter=>20, Weapon.Pistol=>PistolCapacity, Weapon.Dagger=>0, _=>Capacity };
    public bool Automatic=>Gun is Weapon.Lasgun or Weapon.Bolter;
    public float Cycle=>Gun switch { Weapon.Lasgun=>.148f, Weapon.Plasma=>.47f, Weapon.Bolter=>.20f, Weapon.Pistol=>.222f, _=>.58f };
    public void Arm(Weapon kind)
    {
        if(kind==Gun) return;
        Gun=kind;
        stockSlide=0;
        Rounds=Magazine;
        trigger=delay=loaded=lowering=0;
        Equipped=true;
        Aim=0;
        Frame(0);
    }
    public int Jumps {get;private set;}
    public int Landings {get;private set;}
    public int Steps {get;private set;}
    public int Changes {get;private set;}
    public int Reloads {get;private set;}
    public float BobAmount=1,Shake=1,Sensitivity=.0021f*Footwork.MouseSensitivity,Fov=Footwork.VerticalFov169;
    public float ZoomSensitivity=Footwork.AimSensitivity;
    // Hold the reticle's central screen motion steady across different magnifications.
    // Widening the lens while sprinting never speeds up the mouse.
    public float LookGain
    {
        get
        {
            if(Aim<=0 || Fov<=0 || View.Fov<=0)return Sensitivity;
            float screen=MathF.Tan(Math.Min(Fov,View.Fov)*Rad*.5f)/MathF.Tan(Fov*Rad*.5f);
            float zoom=1+(Math.Clamp(ZoomSensitivity,.5f,2)-1)*Ease(Aim);
            return Sensitivity*screen*zoom;
        }
    }
    public void InheritView(Runner last)
    {
        if(last==null || last==this)return;
        Shake=last.Shake;
        BobAmount=last.BobAmount;
        Fov=last.Fov;
        Sensitivity=last.Sensitivity;
        ZoomSensitivity=last.ZoomSensitivity;
        ZoomIndex=last.ZoomIndex;
        power=ScopePower;
    }
    public Quaternion Facing=>Quaternion.CreateFromAxisAngle(UnitY,Heading*Rad);
    public Quaternion AimTurn=>Quaternion.CreateFromYawPitchRoll(Heading*Rad,-Pitch*Rad,0);
    public Vector3 Forward=>Transform(UnitZ,AimTurn);
    // Use the over-shoulder offset for the sight ray, including camera compression against walls.
    // Never bake head sway, landing motion or kick into the authoritative player direction.
    public Vector3 SightOrigin {get;private set;}
    public Vector3 Eye=>Foot+(UnitY*(1.646f-DuckDepth*Crouch-.085f*Slide-.19f*Mantle)+
        Transform(UnitZ*(.124f+.069f*Crouch+.081f*LookingDown),Facing))*BodyScale;
    float LookingDown=>Ease(Math.Clamp((-Pitch-18)/55f,0,1));
    public Vector3 ToWorld(Vector3 p)=>Foot+Transform(p,Facing);
    public Vector3 ToBody(Vector3 p)=>Transform(p-Foot,Quaternion.Conjugate(Facing));
    public Shot? Release {get;private set;}
    public Lens View {get;private set;}
    public Link Rifle {get;private set;}
    public Suit Rig {private get;set;}
    public Vector3 Muzzle=>ToWorld(Rifle.Apply(OriginKit?KitBore:Model.Tip(Gun)));
    public Vector3 Bore=>Transform(UnitZ,Facing*Rifle.Turn);

    public Runner(IField surface,Vector3 position,float yaw)
    {
        field=surface;
        if(!field.Ground(position,out float h) || !float.IsFinite(h+yaw+position.LengthSquared()))
            throw new ArgumentException("Choose a legal entry on the local side");
        Foot=new(position.X,h,position.Z);
        Floor=h;
        Heading=yaw;
        Frame(0);
    }

    public void Interrupt()
    {
        Release=null; Speed=Zero; trigger=0; buffer=0; accumulator=0;
        Run=0; Aim=0; RestCarry();
        cutClock=0; EdgeContact=false; oldAim=true;
        Kick=kickSpeed=lagPitch=lagYaw=Flash=0;
        climbPress=Zero;
        ResetLip(); ResetMotion();
        Frame(0);
    }

    public static float Approach(float a,float b,float speed) => a+Math.Clamp(b-a,-speed,speed);
    static float Ease(float x)=>x*x*(3-2*x);

    bool Try(Vector3 change)
    {
        if(OnLowerWalk(change))return true;
        if(change.LengthSquared()<1e-11f) return true;
        Vector3 candidate=Foot+change;
        if(!field.Ground(candidate,out float y) || !float.IsFinite(y) ||
           y>Foot.Y+Limits.Step || (!AllowLedges && y<Floor-3.2f) || !CanTravel(candidate,y)) return false;
        if(y<Floor-Math.Max(.43f,Limits.Step) && Grounded)
        {
            if(Dodging || sharedFloor.HasValue) return false;
            StepOff();
        }
        if(y>Floor+.205f && !(AllowLedges && !Grounded && y<Foot.Y-.08f))
        {
            var top=new Vector3(candidate.X,y,candidate.Z);
            if(y>Floor+Limits.Step && Grounded ||
               field is ITraverse scene && !scene.Clearance(top,top,(1.82f-DuckDepth*Crouch)*BodyScale,.207f)) return false;
        }
        Floor=y;
        if(Grounded || candidate.Y<y) candidate.Y=y;
        Foot=candidate;
        return true;
    }

    void Tick(Input controls)
    {
        const float dt=Interval;
        Age+=dt;
        Recovery(dt);
        FitStock(dt);
        edgeJump=Math.Max(0,edgeJump-dt);
        if(Automatic) delay=Math.Max(0,delay-dt);
        Flash=Math.Max(0,Flash-dt);
        // Stock and shoulder. This damped return is integrated at the movement tick rate.
        kickSpeed+=(-532*Kick-28.8f*kickSpeed)*dt;
        Kick+=kickSpeed*dt;
        lagYaw*=.84f;
        lagPitch*=.84f;
        // Follow an impact with a short compression, then recover. An
        // instantaneous 54 mm eye offset used to arrive on the contact tick.
        Landing+=(impact-Landing)*.15f;
        impact*=.879f;
        lateralLean=Approach(lateralLean,Math.Clamp(Dot(Speed,Transform(UnitX,Facing))/gait.Walk,-1,1),dt*6);
        slideLean=Approach(slideLean,Math.Clamp(skid*6,0,1),dt*(skid>0?9:6));
        if(loaded>0)
        {
            loaded=Math.Max(0,loaded-dt);
            if(loaded<.00001f) { loaded=0; Rounds=Magazine; Reloads++; }
        }
        Vector3 move=new(controls.Side,0,controls.Ahead);
        if(move.LengthSquared()>1) move=Normalize(move);
        var wish=Transform(move,Facing);
        if(Burst(wish,dt)) return;
        // Above 120 Hz a short jump press may be released before the next simulation tick.
        // Preserve its approach direction for just that tick, together with the existing jump buffer.
        var intent=climbPress.LengthSquared()>.01f?climbPress:wish;
        climbPress=Zero;
        if(TryLip(intent,dt))return;
        if(Climbing || (buffer>0 && Grounded && BeginClimb(intent)))
        {
            LiftOver(dt);
            return;
        }
        if(buffer>0) TakeOff();
        buffer=Math.Max(0,buffer-dt);
        Skid(controls,wish,dt);
        Held=Approach(Held,Equipped && lowering<=0?1:0,dt*(changing?6.4f:OriginKit?5.1f:3.8f));
        if(Held<=0)
        {
            lowering=0;
            if(changing) ChangeGrip();
        }
        bool aiming=controls.Aim && Equipped && Held>.96f && !Loading && Obstruction<.2f;
        bool sprint=controls.Sprint && !controls.Slow && controls.Ahead>.2f && !controls.Low && !aiming &&
                    !Loading && trigger<=0 && !(controls.Shoot && Equipped && Automatic) && delay<.41f && CanSprint(dt);
        Run=Approach(Run,sprint?1:0,dt*(trigger>0?10:aiming?7.7f:sprint?1/Footwork.CarryTime:5.8f));
        Aim=Approach(Aim,aiming?1:0,dt*(aiming?1/Footwork.AimTime:6.8f));
        Shape(controls.Low,dt);
        modeBlend=Approach(modeBlend,Shoulder?1:0,dt*7);
        float normal=controls.Slow?Limits.Slow:gait.Walk;
        float pace=normal+(gait.Sprint-normal)*Run;
        pace=(pace+(Limits.Duck-pace)*Crouch)*(1-(1-Footwork.AimScale)*Aim);
        Vector3 target=skid>0?shove*(Limits.Duck+(gait.Slide-Limits.Duck)*Ease(skid/.635f)):wish*pace;
        Vector3 diff=target-Speed;
        float acc=(Grounded?(move==Zero?gait.Braking:gait.GroundAcceleration):gait.AirAcceleration)*dt;
        if(Suspended&&!Grounded)AirSteer(wish,dt);else Speed+=diff.LengthSquared()>acc*acc?Normalize(diff)*acc:diff;
        Vector3 start=Foot;
        var shift=Speed*dt;
        if(!Try(shift))
        {
            if(!Try(UnitX*shift.X)) Speed=new(0,0,Speed.Z);
            if(!Try(UnitZ*shift.Z)) Speed=new(Speed.X,0,0);
        }
        float distance=Distance(start,Foot);
        if(!sharedFloor.HasValue) Odometer+=distance;
        if(!Grounded)
        {
            float down=vertical;
            Freefall(dt,controls.JumpHeld);
            if(Grounded)
            {
                LastTouchdown=Math.Max(0,-down);
                if(field is ILipRoute edge)edge.EdgeEnd();
            }
        }
        if(!sharedFloor.HasValue && Grounded && skid<=0) StepPhase(distance);
        float swaySource=sharedFloor.HasValue && slack>0?GroundSpeed*dt:distance;
        Sway=Approach(Sway,Grounded && skid<=0?Math.Min(1,swaySource/.027f):0,dt*7);
    }

    void StepPhase(float distance)
    {
        int step=(int)MathF.Floor(Stride/MathF.PI+.5f);
        // Distance per boot strike grows with speed. A fixed short step at
        // sprint speed previously triggered seven footfalls every second.
        float pace=sharedFloor.HasValue?GroundSpeed:Speed.Length();
        float length=Math.Clamp(.676f+.156f*Math.Min(pace,gait.Sprint),.75f,1.956f);
        if(Body==FrameClass.Marine)length*=1.073f;
        Stride+=distance*MathF.PI/length;
        if((int)MathF.Floor(Stride/MathF.PI+.5f)>step) Steps++;
    }

    public void Advance(float dt,Input c)
    {
        if(!float.IsFinite(dt+c.Side+c.Ahead+c.Pitch+c.Yaw) || dt<0 || dt>.4f) { Interrupt(); return; }
        Release=null;
        c=KitInput(c,Math.Min(.125f,dt));
        float factor=LookGain;
        lagYaw=Math.Clamp(lagYaw-c.Yaw*factor*Rad*.32f,-.051f,.051f);
        lagPitch=Math.Clamp(lagPitch+c.Pitch*factor*Rad*.29f,-.044f,.044f);
        Heading=MathF.IEEERemainder(Heading+Math.Clamp(c.Yaw*factor,-135,135),360);
        Pitch=Math.Clamp(Pitch+Math.Clamp(c.Pitch*factor,-110,110),-86,84);
        if(c.Mode) { Shoulder=!Shoulder; Changes++; }
        if(c.Draw)
        {
            Equipped=!Equipped;
            DropReload();
        }
        Dial(c,dt);
        DashButton(c.Dash && !c.Jump);
        if(c.Jump && !Climbing && !Dodging)
        {
            buffer=.108f;
            climbPress=Grounded?Transform(new Vector3(c.Side,0,c.Ahead),Facing):Zero;
        }
        // A manual shot is born at the display boundary, between simulation ticks.
        // Keep the bolt on that clock so a 580 ms click lands at 50 and 100 Hz too.
        if(!Automatic)
        {
            delay-=Math.Min(dt,.125f);
            if(delay<.000002f)delay=0;
        }
        if(c.Shoot && Equipped && Held>.98f && delay<=0 && Rounds>0 && !Servicing && !Blocked) trigger=.22f;
        if((c.Reload || (c.Shoot && Rounds==0)) && Equipped && Rounds<Magazine && !Servicing && ReloadDuration>0)
        {
            emptyStart=Rounds==0;
            loaded=ReloadDuration+(float)accumulator;
        }
        float remaining=delay;
        float elapsed=0;
        bool pressed=c.Shoot && Equipped && Held>.98f && Rounds>0 && !Servicing && !Blocked;
        accumulator+=Math.Min(dt,.125f);
        while(accumulator+1e-9>=Interval)
        {
            Tick(c);
            if(OriginKit)FollowCarry(c);
            elapsed+=Interval;
            accumulator-=Interval;
        }
        if(Loading && Rounds<Magazine && Reload>=CyclePlan.Seat.At)Rounds=Magazine;
        Follow(dt,c);
        Frame(dt);
        // A manual click on the frame the bolt returns counts. Earlier clicks
        // expire on that frame. Only automatic weapons inherit timing overshoot.
        if(pressed && delay<=0)trigger=.22f;
        if(Blocked || Loading || Climbing || Dodging) { trigger=0; EdgeContact=false; }
        if(trigger>0 && !(buffer>0 && Grounded) && Equipped && !Loading && delay<=0 && Held>.98f && Run<.025f && Rounds>0)
        {
            trigger=0;
            var eye=SightOrigin;
            var goal=eye+Forward*field.Reach(eye,Forward,Range,0);
            Vector3 m=Muzzle;
            var line=goal-m;
            if(Dot(line,Forward)<.05f) return;
            Vector3 dir=Normalize(line);
            float range=field.Reach(m,dir,line.Length(),0);
            float late=Automatic && pressed && remaining>0?Math.Clamp(elapsed-remaining,0,Cycle*.5f):0;
            Shots++; Rounds--; delay=Cycle-late; Flash=.072f;
            float brace=(1-.21f*Crouch)*(1-.28f*Aim)*(Gun==Weapon.Lasgun?.32f:Gun==Weapon.Bolter?.60f:Gun==Weapon.Pistol?.54f:1f);
            Kick=.70f*brace;
            kickSpeed=29f*brace;
            Release=new(m,dir,m+range*dir,Shots);
            Frame(0);
        }
        trigger=Math.Max(0,trigger-dt);
    }

    Vector3 ShoulderRest=>Body==FrameClass.Marine?
        new(.97f,.114f,-1.73f+.43f*Aim):new(.485f,-.042f,-1.52f+.47f*Aim);
    void Frame(float dt)
    {
        float pose=Ease(Crouch);
        float bob=BobAmount*(1-.93f*Aim)*Sway;
        float side=MathF.Sin(Stride);
        float up=MathF.Cos(Stride*2);
        float breath=MathF.Sin(Age*1.72f);
        Vector3 sway=new(side*.011f*bob,.011f*up*bob+.003f*breath*BobAmount-Landing*.052f*Shake,0);
        float chest=UnitHands.Mix*BobAmount*Sway*(1-Aim);
        var step=UnitHands.Torso*new Vector3(.32f,.27f,.21f);
        sway+=chest*(step-new Vector3(side*.0086f,up*.0086f,0));
        var anchor=Eye+Transform(sway,Facing);
        float roll=Shake*(bob*side*.0046f-lateralLean*.012f*(1-Aim)+Kick*.013f-.034f*Slide+.017f*Mantle-
            .032f*DashWeight*Dot(DashHeading,Transform(UnitX,Facing)));
        // Keep apparent recoil legible at high magnification. Cosmetic movement
        // never perturbs the authoritative line from the shoulder to the target.
        float damping=Gun==Weapon.Sniper && !Shoulder?
            1-Ease(Aim)*(1-MathF.Min(1,MathF.Sqrt(3.4f/power))):1;
        var lens=Quaternion.CreateFromYawPitchRoll(Heading*Rad,-Pitch*Rad-.042f*Kick*Shake*damping,roll);
        float shoulder=Ease(modeBlend);
        // With the actual Intercessor mesh the shoulder pad reaches beyond the human sight line.
        // Move the camera and the aiming ray by the same amount before shortening for a wall.
        var rest=ShoulderRest;
        Vector3 boom=Transform(rest*shoulder,lens);
        if(field is Bay && shoulder>0)boom=Bay.ConfineCamera(anchor,boom);
        float len=boom.Length();
        if(len>1e-4f)
        {
            var dir=boom/len;
            float reach=field.Reach(anchor,dir,len,.145f);
            if(reach<len)boom=dir*Math.Clamp(reach-.025f,0,len);
        }
        float fraction=len<.0001f?0:boom.Length()/len;
        if(Body==FrameClass.Marine && fraction<.78f && shoulder>.84f)
        {
            boom=Zero;
            fraction=0;
        }
        SightOrigin=field is Bay?anchor+boom:Eye+Transform(rest*(shoulder*fraction),AimTurn);
        bool outside=boom.Length()>.48f;
        View=new(anchor+boom,lens,Fov+4.3f*Run+3.5f*Slide+DashWeight*5.2f*Shake-
                 (outside?19:Gun==Weapon.Sniper?Fov-ScopedFov:26)*Footwork.AimRaise(Aim),outside);
        if(OriginKit) { KitPose(dt);return; }
        if(Gun==Weapon.Bolter) { BoltPose(dt);return; }
        float ready=Ease(Held);
        var localAim=Quaternion.CreateFromAxisAngle(UnitX,-Pitch*Rad);
        var eye=ToBody(Eye);
        Vector3 raise=eye+Transform(new Vector3((.181f-.062f*pose)*(1-Aim),
            -.312f+(Gun==Weapon.Sniper?.107f:.070f)*Aim+.051f*pose*(1-Aim),.242f-.104f*pose-.011f*Aim),localAim);
        // Work from the shoulder when aiming high so the forward grip does not outstretch the support arm.
        float sky=MathF.Sin(Math.Clamp(Pitch,0,90)*Rad);
        var closeGrip=new Vector3(.086f*(1-Aim),-.161f*(1-Aim),.168f);
        raise-=Transform(closeGrip*sky,localAim);
        raise.Z=Math.Max(raise.Z,.176f+.118f*LookingDown);
        raise.Y-=LookingDown*.148f;
        raise.X+=.039f*LookingDown*(1-Aim);
        // Keep the housing outside the right cheek, even when shouldering from a deep crouch.
        float cheek=Gun==Weapon.Sniper?.146f:Math.Max(.118f,.185f*sky);
        raise.X=Math.Max(raise.X,eye.X+cheek*(1-Aim));
        // A locked rear sight stays on the eye vector. Applying the hip clearance clamp
        // here used to pull the receiver right through the aiming ray on steep descents.
        float sight=Gun is Weapon.Lasgun or Weapon.Plasma?Footwork.AimRaise(Aim):0;
        if(sight>0)
        {
            float y=Gun==Weapon.Plasma?-.280f:-.217f;
            float z=.231f+.061f*LookingDown-.072f*sky-.034f*Kick;
            var line=eye+Transform(new Vector3(0,y,z),localAim);
            raise=Lerp(raise,line,sight);
        }
        var carry=Quaternion.CreateFromAxisAngle(UnitX,-Math.Clamp(Pitch,-43,78)*Rad*(Pitch>0?.93f:.80f));
        var resting=eye+Transform(new Vector3(.284f,-.342f,.313f),carry);
        // Check the barrel and the short distance from the shoulder before settling the weapon.
        var origin=Eye+Transform((raise-eye)+Transform(new Vector3(0,Model.Tip(Gun).Y,0),localAim),Facing);
        var shoulderToBore=origin-Eye;
        var away=shoulderToBore.Length();
        float clearance=field.Reach(origin,Forward,Model.Clearance(Gun)+.11f,.048f);
        if(away>1e-4f && field.Reach(Eye,shoulderToBore/away,away,.05f)<away-.003f) clearance=0;
        Blocked=clearance<Model.Clearance(Gun)+.075f;
        // Collision always vetoes a shot on the current frame. A service
        // pose can fold away more slowly without accepting a blocked shot.
        float foldRate=Servicing?(Blocked?3.15f:3.6f):(Blocked?16:8);
        Obstruction=Approach(Obstruction,Blocked?1:0,dt*foldRate);
        float tuck=Math.Max(CarryRaise,Ease(Math.Max(Obstruction,Math.Max(Mantle,DashWeight))));
        var pivot=Lerp(raise,resting,tuck)+sway*.72f;
        pivot+=new Vector3(-.081f*tuck,0,-.11f*tuck);
        pivot.Y-=.098f*LookingDown*tuck;
        pivot+=Transform(new Vector3(.011f*side*bob*tuck,-.009f*up*bob*tuck+.011f*Landing*Shake,
            .016f*MathF.Sin(2*Stride)*bob*tuck),carry);
        float turnWeight=(1-Aim)*(1-tuck)*BobAmount;
        pivot+=Transform(new Vector3(lagYaw*.22f*turnWeight,.014f*Kick-.21f*turnWeight*lagPitch,
            -.092f*Kick-(Gun==Weapon.Sniper?.012f*MathF.Sin(MathF.PI*Math.Clamp((.58f-delay-.135f)/.172f,0,1)):0)),localAim);
        Quaternion port=carry*Quaternion.CreateFromYawPitchRoll(-.909f,.041f,-.515f);
        // Hold the long barrel down across the body. An upward tuck used to put the stock inside the camera.
        float fold=Ease(Math.Max(Obstruction,Mantle));
        port=Quaternion.Slerp(port,Quaternion.CreateFromYawPitchRoll(-1.79f,.69f,-.38f),fold);
        pivot=Lerp(pivot,eye+new Vector3(.168f,-.366f,.067f),fold);
        var lower=Quaternion.CreateFromYawPitchRoll(-.044f*LookingDown*(1-Aim),0,-.18f*LookingDown*(1-Aim));
        var turn=Quaternion.Slerp(localAim*lower,port,tuck);
        pivot+=MatchRearSight(eye,localAim,pivot,turn);
        CarryMotion(ref pivot,ref turn,localAim);
        ShoulderPort(ref pivot,turn,localAim,eye,fold);
        // Tuck the butt under the shoulder when sighting up a steep bank.
        // Move laterally in view space, with the sights free to lock on target.
        float overhead=Ease(Math.Clamp((Pitch-32)/45,0,1))*(1-Aim)*(1-fold);
        pivot+=Transform(new Vector3(.055f-.08f*Run,-.052f-.018f*Run,Gun==Weapon.Sniper?-.026f:.026f)*overhead,localAim);
        // Keep a steep downward aim in the space between the knees and
        // the line of sight. Shift the grip and the butt together.
        float down=Ease(Math.Clamp((-Pitch-48)/36,0,1))*(1-Aim)*(1-fold);
        pivot+=Transform(new Vector3(-.013f,-.225f+.098f*pose,.087f+.019f*pose-(Gun==Weapon.Sniper?.100f*(1-pose):0))*down,localAim);
        float recoil=.108f+(.042f*Shake+.012f-.108f)*sight;
        turn=Quaternion.Normalize(turn*Quaternion.CreateFromYawPitchRoll(
            lagYaw*turnWeight,lagPitch*turnWeight-recoil*Kick,bob*.012f*side-.036f*Kick-.095f*Slide));
        if(Gun==Weapon.Sniper && Servicing)
        {
            float weight=ActionParts.Raise*(1-Obstruction)*(1-Mantle);
            var load=Quaternion.CreateFromYawPitchRoll(-.57f,-.193f,-.881f);
            var axis=Quaternion.CreateFromAxisAngle(UnitX,-Math.Clamp(Pitch,-35f,27f)*Rad*.54f);
            // Bring the charging handle to the palm with a short shift across the chest.
            var offset=new Vector3(.208f,-.189f,.249f)-new Vector3(.049f,.015f,.038f)*ActionParts.Pull;
            // Keep the withdrawing magazine in the lower view, then turn the action toward the support hand.
            float service=1-Ease(Math.Clamp((ServicePose-.692f)/.142f,0,1));
            float elevated=Ease(Math.Clamp(Pitch/54,0,1));
            // Keep the open well to the right of the sight line, leaving the
            // fight visible. Bring it closer to the shoulder on steep slopes.
            float foldIn=Ease(Math.Clamp((Math.Abs(Pitch)-18f)/45f,0,1));
            var present=Quaternion.CreateFromYawPitchRoll(-.113f-1.052f*foldIn,-.326f+.144f*foldIn,
                -.706f+.631f*foldIn+.58f*elevated);
            load=Quaternion.Slerp(load,present,service);
            var follow=Quaternion.CreateFromAxisAngle(UnitX,-Math.Clamp(Pitch,-49f,65f)*Rad*.99f);
            axis=Quaternion.Slerp(axis,follow,service);
            var raised=Lerp(new Vector3(.224f,-.161f,.26f),new Vector3(.132f,-.064f,.342f),foldIn);
            float fetch=Ease(Math.Clamp((.043f-ActionParts.Magazine.Shift.Y)/.193f,0,1));
            float liftBox=Ease(Math.Clamp((Pitch-7)/24,0,1));
            raised.Y+=fetch*.096f*liftBox;
            offset=Lerp(offset,raised-new Vector3(.058f,-.032f,.204f)*elevated,service);
            pivot+=new Vector3(-.063f,.086f,0)*Obstruction*ActionParts.Raise;
            var at=eye+Transform(offset,axis);
            pivot=Lerp(pivot,at+sway*.36f,weight);
            turn=Quaternion.Slerp(turn,axis*load,weight);
        }
        if(Gun is Weapon.Plasma or Weapon.Lasgun && Servicing)
        {
            var cell=CellPose;
            float weight=cell.Show*(1-Obstruction)*(1-Mantle);
            float high=Ease(Math.Clamp(Pitch/61f,0,1));
            float low=Ease(Math.Clamp(-Pitch/75f,0,1));
            var angle=Quaternion.CreateFromAxisAngle(UnitX,-Math.Clamp(Pitch,-58,86)*Rad*(.94f+.055f*high));
            var inspect=Quaternion.CreateFromYawPitchRoll(-1.126f,-.137f+.106f*low,-.432f+.45f*high+.054f*cell.Seat);
            var hold=new Vector3(.127f-.061f*high+.052f*low,-.083f-.049f*low+.006f*cell.Seat,.358f-.193f*high);
            // Lift the well as the cell comes out. The side of the cell and the
            // grasping hand should stay visible at the lowest point of the change.
            float extension=Math.Clamp((cell.Hand.Y+(Gun==Weapon.Plasma?.112f:.107f))/-.166f,0,1);
            float expose=cell.Touch*(.19f+.81f*Ease(extension));
            hold+=new Vector3(-.009f,.080f,.033f)*expose;
            hold+=new Vector3(-.018f,.043f,.106f)*high;
            pivot=Lerp(pivot,eye+Transform(hold,angle)+sway*.337f,weight);
            turn=Quaternion.Slerp(turn,angle*inspect,weight);
        }
        var stowed=new Link(new Vector3(.18f,1.114f-.44f*pose,-.233f),
                            Quaternion.CreateFromYawPitchRoll(.44f,1.22f,-.28f));
        if(Rig!=null)pivot=Rig.FitGrip(this,pivot,turn,localAim);
        Rifle=Link.Mix(stowed,new(pivot,turn),ready);
    }
}
