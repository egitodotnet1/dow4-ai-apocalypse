// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Text;
using System.Numerics;
namespace Demeisen.Chaos;
internal enum ActionId { Idle=0, Travel=1, Fire=2, Strike=3 }
internal readonly struct Pose {
    public readonly Vector3 P;
    public readonly Quaternion Q;
    public readonly Vector3 S;
    public Pose(Vector3 p,Quaternion q,Vector3 scale){P=p;Q=q;S=scale;}
    public static Pose Mix(in Pose a,in Pose b,float t){
        if(t<=0f)return a;
        if(t>=1f)return b;
        return new Pose(Vector3.Lerp(a.P,b.P,t),Quaternion.Normalize(Quaternion.Slerp(a.Q,b.Q,t)),Vector3.Lerp(a.S,b.S,t));
    }
}
internal sealed class Track {
    public readonly ActionId Id;
    public readonly int Count;
    public readonly float Fps, Duration;
    public readonly Pose[] Data;
    public Track(ActionId id,int count, float fps,Pose[] data){
        Id=id;Count=count;Fps=fps;Duration=(count-1)/fps;Data=data;
    }
    public void Sample(float seconds,Pose[] dst){
        float frame=Math.Clamp(seconds*Fps,0f,Count-1f);
        int a=Math.Min((int)frame,Count-2);
        float t=frame-a;
        int k=a*dst.Length;
        for(int i=0;i<dst.Length;i++,k++)dst[i]=Pose.Mix(Data[k],Data[k+dst.Length],t);
    }
}
internal sealed class Library {
    public readonly int[] Parent;
    public readonly bool Scaled;
    public readonly Drive[] Drives;
    public readonly Track[] Tracks=new Track[4];
    internal Track[] ArmTracks;
    internal string ArmModel;
    public Library(Stream stream){
        using var r=new BinaryReader(stream,Encoding.ASCII,true);
        if(!stream.CanSeek||stream.Length>96*1024*1024)throw new InvalidDataException("pose length");
        var tag=Encoding.ASCII.GetString(r.ReadBytes(8));
        Scaled=tag=="AIApose3";
        if(!Scaled&&tag!="AIApose2"&&tag!="AIApose4")throw new InvalidDataException("pose header");
        int count=r.ReadInt32(),roles=r.ReadInt32();
        if(count<1||count>512||roles<1||roles>4)throw new InvalidDataException("pose size");
        Parent=new int[count];
        for(int i=0;i<count;i++){
            int p=r.ReadInt32();
            if(p< -1||p>=i) throw new InvalidDataException("joint hierarchy");
            Parent[i]=p;
        }
        for(int i=0;i<roles;i++){
            int code=r.ReadInt32(),n=r.ReadInt32();float fps=r.ReadSingle();
            if((uint)code>=4||Tracks[code]!=null||n<2||n>4096||!(fps>=1f&&fps<=120f)||stream.Length-stream.Position<(Scaled?40L:28L)*count*n)
                throw new InvalidDataException("track header");
            var data=new Pose[n*count];
            for(int j=0;j<data.Length;j++){
                var p=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                var q=new Quaternion(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                if(!(p.LengthSquared()<10000f&&MathF.Abs(q.LengthSquared()-1f)<.002f))throw new InvalidDataException("pose values");
                var s=Scaled?new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle()):Vector3.One;
                if(!(s.X>=.001f&&s.Y>=.001f&&s.Z>=.001f&&s.LengthSquared()<100f))throw new InvalidDataException("joint scale");
                data[j]=new Pose(p,Quaternion.Normalize(q),s);
            }
            Tracks[code]=new Track((ActionId)code,n,fps,data);
        }
        if(tag=="AIApose4"){
            int mounts=r.ReadInt32();
            if(mounts<1||mounts>16)throw new InvalidDataException("drive count");
            Drives=new Drive[mounts];var taken=new bool[count];
            for(int i=0;i<mounts;i++)Drives[i]=new Drive(r,count,taken);
        }else Drives=Array.Empty<Drive>();
        if(Tracks[0]==null||stream.Position!=stream.Length)throw new InvalidDataException("incomplete bank");
    }
    public static Library Load(string f){using var s=File.OpenRead(f);return new Library(s);}
}
internal sealed partial class Player {
    readonly GroundStep steps;
    readonly FlatStep flat;
    internal bool TracksGround=>steps!=null||flat!=null;
    internal void ResetSteps(){steps?.Reset();flat?.Reset();}
    public readonly Library Lib;
    public readonly Pose[] Output;
    readonly Pose[] move,attack;
    readonly Track[] playback;
    readonly float stride,returnPhase;
    readonly ReleasePose linger;
    readonly bool turningIdle,hover;
    readonly Quaternion[] prior;
    readonly Recipe model;
    readonly LegionSole sole;
    readonly Momentum follow;
    readonly Bearing weight;
    readonly Bearing.Lash tether;
    readonly Footing stance;
    readonly Carry grip;
    internal readonly HeraldFlow Low;
    internal readonly Serpent Coil;
    readonly bool crew;
    readonly Airborne flyer;
    readonly float[] strikeClock;
    readonly float[] distance;
    float idleTime,moveTime,travel,elapsed,fadeIn,fadeOut;
    ActionId role;
    readonly int sequenceCount;
    int section,returned,played;
    internal OracleArms Arms;
    internal readonly SiegeBuffer Battery;
    internal void Eyes(Iris source,Span<float> values){
        source.Sample(idleTime,moveTime,Ease(travel),0,0,0,values);
        Arms?.Write(source,values);
    }
    public ActionId Current=>role!=ActionId.Idle?role:travel>.5f?ActionId.Travel:ActionId.Idle;
    public float Weight {get;private set;}
    internal float CastAge=>role==ActionId.Fire&&fadeOut<=0?elapsed:-1f;
    internal float StrokeAge=>role==ActionId.Strike&&fadeOut<=0?elapsed:-1f;
    public Player(Library lib,int seed,Recipe d,bool foldingCrew=false){
        crew=foldingCrew;flyer=Airborne.Match(d,lib);strikeClock=Heft.Match(d,lib);
        steps=crew||d.Key=="cr_cultist_autogun"?null:GroundStep.Match(d,lib);flat=FlatStep.Match(d,lib);
        Lib=lib;stride=d.Stride;model=d;sole=LegionSole.Get(d);stance=Footing.Match(d);Low=HeraldFlow.Match(d,seed);Coil=Serpent.Match(d,lib,seed);
        if(d.Key==SiegeBuffer.Key)Battery=new SiegeBuffer(lib);
        distance=new float[lib.Drives.Length];
        Output=new Pose[lib.Parent.Length];move=new Pose[Output.Length];attack=new Pose[Output.Length];
        uint h=unchecked((uint)seed*2654435761u);
        h^=h>>16;h=unchecked(h*2246822519u);h^=h>>13;
        idleTime=(h&65535)/65536f*lib.Tracks[0].Duration;
        moveTime=(h>>16)/65536f*(lib.Tracks[1]?.Duration??1);
        turningIdle=Ground.BlueRig(d);
        hover=Ground.FlamerRig(d);
        returnPhase=idleTime*.28f;
        playback=turningIdle?ArmBank.Fit(lib,d):lib.Tracks;
        var cuts=playback[3];
        if(cuts!=null&&cuts.Fps==60f)sequenceCount=d.Key switch{
            "lw_crowned" when cuts.Count==379=>3,
            "lw_brass" when cuts.Count==245=>2,
            "lw_mire" when cuts.Count==267=>2,
            _=>0
        };
        playback[0].Sample(idleTime,Output);
        sole?.Place(Output,Lib.Parent,0);
        stance?.Settle(Output,Lib.Parent);
        if(turningIdle)prior=Ground.Start(Output);
        linger=ReleasePose.Match(d,lib);
        follow=Momentum.Attach(d,Output);weight=Bearing.Get(d);
        if(d.Key=="lw_crowned")tether=new Bearing.Lash();
        grip=HandStops.Get(d);
        grip?.Bend(Output,Lib.Parent);
        weight?.Apply(Output,Lib.Parent,tether,0);
    }
    static float Ease(float v){v=Math.Clamp(v,0,1);return v*v*(3-2*v);}
    static float Advance(float v,float amount,float period){return (v+amount)%period;}
    public static float Scale(float x,float z){
        float s=MathF.Sqrt(MathF.Abs(x*z));
        return s>.025f&&s<32f?s:1f;
    }
    public void StepWorld(float dt,float velocity,float metres,float yaw,float size,ActionId intent,float strafe=0){
        if(!(dt>0&&float.IsFinite(dt)))return;
        if(!(size>.025f&&size<32f))size=1;
        float interval=MathF.Min(.25f,dt),left=interval;
        while(left>.00001f){
            float step=MathF.Min(.1f,left),part=step/interval;
            Tick(step,velocity/size,intent,metres*part/size,yaw*part,strafe*part/size);
            left-=step;
        }
    }
    public void Tick(float dt,float speed,ActionId intent)=>Tick(dt,speed,intent,dt*speed,0);
    public void Tick(float dt,float speed,ActionId intent,float metres,float radians,float strafe=0){
        if(!(dt>0)||!float.IsFinite(dt))return;
        AdvanceTracks(dt,speed,Arms!=null||Battery!=null?ActionId.Idle:intent);
        linger?.Mix(Output,dt,role,fadeOut,Weight);
        Battery?.Tick(dt,intent,Output);
        Arms?.Tick(dt,intent,Output);
        follow?.Apply(Output,dt,
            role==ActionId.Strike && fadeOut==0f && model.Key=="lord" &&
            Output.Length==31 && playback[3].Count==46 && playback[3].Fps==30f
            ? elapsed : -1f);
        flyer?.Follow(Output,dt,metres,radians,Weight);
        Low?.Apply(Output,Lib.Parent,dt,metres,radians,strafe,Weight);
        Coil?.Apply(Output,dt,metres,radians,strafe,Weight);
        sole?.Place(Output,Lib.Parent,Ease(travel));
        if(crew)CrewFloor.Plant(Output,Lib.Parent);
        stance?.Settle(Output,Lib.Parent);
        if(turningIdle){
            Ground.Continue(Output,prior,dt);
            if(playback!=Lib.Tracks){
                float moveWeight=Ease(travel);
                bool blue=model.Key=="blue";
                ArmBank.Guide(Output,moveWeight,Weight,role,blue);
                ArmBank.ClearStep(Output,moveWeight*Weight,blue);
            }
        }
        if(turningIdle||hover)Ground.Plant(Output,Lib.Parent,turningIdle,model.Key=="shadow");
        for(int i=0;i<Lib.Drives.Length;i++){
            var d=Lib.Drives[i];
            distance[i]=d.Advance(distance[i],metres,radians);
            d.Apply(Output,distance[i]);
        }
        steps?.Apply(Output,dt,metres,radians,strafe,travel,Weight);
        flat?.Apply(Output,dt,metres,radians,strafe,travel,Weight);
        grip?.Bend(Output,Lib.Parent);
        if(tether!=null && role==ActionId.Fire)CastArc.Weigh(Output,Lib.Parent,elapsed,Weight);
        if(tether!=null && (role==ActionId.Fire||role==ActionId.Strike))
            Regather.Blend(playback[(int)role],Output,Lib.Parent,elapsed,Recovery,Weight,section);
        tether?.SetPace(dt,travel);
        weight?.Apply(Output,Lib.Parent,tether,dt);
        if(strikeClock!=null)Heft.Lift(strikeClock,Output,Lib.Parent);
    }
    void AdvanceTracks(float dt,float speed,ActionId intent){
        // No movement or attack is sent to the simulation. A paused battle also pauses the body.
        if(!(dt>0)||!float.IsFinite(dt))return;
        dt=MathF.Min(dt,.12f);
        speed=float.IsFinite(speed)?Math.Clamp(speed,0,90):0;
        var lib=playback;
        // This donor idle rotates through 180 degrees. Crossing that angle
        // half-way into a blend changes the shortest arc and flips the body.
        // Hold the departure frame. Resume a quiet part of the same donor
        // only after the first pose no longer contributes to the result.
        if(!turningIdle||(travel==0f&&speed<=.36f&&role==ActionId.Idle&&intent==ActionId.Idle))
            idleTime=Advance(idleTime,dt,lib[0].Duration);
        else if(travel>=1f||Weight>=1f)idleTime=returnPhase;
        lib[0].Sample(idleTime,Output);
        if(lib[1]!=null){
            var tr=lib[1];
            float target=speed>.36f?1:speed<.12f?0:travel;
            float deploy=crew?.68f:QuickTransfer?.29f:.38f;
            travel+=Math.Clamp(target-travel,-dt/deploy,dt/deploy);
            if(travel>0f){
                float rate=stride>0?Math.Clamp(speed*tr.Duration/stride,.12f,2.8f):1f;
                if(QuickTransfer && target==0)rate=MathF.Max(rate,.34f);
                moveTime=flyer!=null?idleTime:Advance(moveTime,dt*rate,tr.Duration);tr.Sample(moveTime,move);
                float blend=Ease(travel);
                if(Arms!=null)OracleArms.CarrySpin(Output,move);
                if(follow!=null)follow.Mix(Output,move,blend);
            else for(int i=0;i<Output.Length;i++)Output[i]=Pose.Mix(Output[i],move[i],blend);
            }
        }
        if(intent!=ActionId.Fire&&intent!=ActionId.Strike)intent=ActionId.Idle;
        if(role==ActionId.Idle&&intent!=ActionId.Idle&&lib[(int)intent]!=null){
            role=intent;elapsed=0;fadeIn=0;fadeOut=0;
            if(sequenceCount>1&&role==ActionId.Strike){section=returned;played=0;}
        }
        Weight=0;
        if(role==ActionId.Idle)return;
        var act=lib[(int)role];
        if(!PoseAction(dt,intent,act))return;
        if(flyer!=null)Airborne.Breathe(Output,attack,Weight);
        else if(crew){
            // A deployed tube and its two hinged legs have a common pivot. Never
            // splice standing fire into the run with a half-folded mortar.
            float planted=Weight*(1f-Ease(travel));
            for(int i=0;i<Output.Length;i++)Output[i]=Pose.Mix(Output[i],attack[i],planted);
        }else if(follow!=null&&(model.Mask.Length==0||travel<=0))follow.Mix(Output,attack,Weight);
        else Overlay.Mix(Output,attack,Lib.Parent,model,Weight,Ease(travel),role==ActionId.Fire);
    }
}
