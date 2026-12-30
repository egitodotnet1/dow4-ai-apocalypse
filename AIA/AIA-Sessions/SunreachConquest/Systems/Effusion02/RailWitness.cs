using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// The host keeps all combat and show/hide decisions. A single observer can
// hear the passing round before the gun and see an impact before either.
// This class only advances when the caller advances the simulation clock.
public readonly record struct RailPulse(float Muzzle,float Sonic,float Impact,float Total,Vector3 Source);

internal struct RailFront
{
    internal bool Heard;
    internal float Age,Gain,Strength;
    internal Vector3 Source;
    double arrival;
    float weight;

    internal void Pass(Vector3 eye,double now,double when,Vector3 point,float scale,float amplitude,float duration)
    {
        // Once crossed, keep the event and the acoustic point fixed. A camera
        // walking back through a front cannot restart the report or kick.
        if(!Heard)
        {
            if(!(amplitude>0&&now>=when))return;
            Heard=true;
            arrival=when;
            weight=amplitude;
            Source=point;
        }
        Age=(float)(now-arrival);
        float d=Distance(eye,Source);
        float edge=Math.Clamp((2100-d)/500,0,1);
        Gain=weight*edge/Sqrt(1+d*d/(scale*scale));
        float k=Age/duration;
        Strength=k<1?Gain*Min(1,.44f+25*k)*(1-k)*(1-k)*Exp(-1.4f*k):0;
    }
}

public sealed class RailWitness
{
    public const float SoundSpeed=345;
    // The far corner needs 10.5 seconds of travel followed by the diffuse tail.
    const float Life=18;
    const double Mach=RailControl.Speed/(double)SoundSpeed;
    static readonly float tangent=(float)(1/Math.Sqrt(Mach*Mach-1));
    public RailPulse Pulse {get;private set;}
    public bool Active=>Shot.Number>0;
    public float Charge {get;private set;}
    public float Age {get;private set;}
    public float ImpactAge=>Age-Shot.FlightTime;
    public bool Hit=>Active&&Material!=ImpactKind.None&&ImpactAge>=0&&(Allowed&Signs.Hit)!=0;
    public Signs Allowed {get;private set;}
    public ImpactKind Material {get;private set;}
    public double Clock {get;private set;}
    internal Vector3 Origin,Axis,Up,Eye;
    internal RailFront Report,Passage,Collision,Breakout;
    internal const float HeaveTime=.084f, BreakTime=.154f;
    internal GroundStrike Site {get;private set;}
    internal bool Through=>Hit&&Allowed==Signs.All&&Site.Accepted&&Site.Serial==Shot.Number;
    internal RailShot Shot;
    int last;
    bool tracked;

    static Signs Trim(Signs mask)
    {
        mask&=Signs.All;
        return mask==Signs.All?mask:mask&~Signs.Path;
    }

    static bool Finite(Vector3 p)=>float.IsFinite(p.LengthSquared());
    static bool Unit(Vector3 p)=>Abs(p.LengthSquared()-1)<.005f;

    void Retire()
    {
        Shot=default;
        Age=0;
        Material=ImpactKind.None;
        Allowed=Signs.None;
        Report=Passage=Collision=Breakout=default;
        Site=default;
        Pulse=default;
    }

    // Keep the last observed serial even on observer handoff. A delayed
    // callback or a redraw of that same shot cannot replay it after Clear.
    // Construct one new observer for each new battle.
    public void Clear()
    {
        Retire();
        Charge=0;
        Origin=Axis=Up=Eye=default;
        tracked=false;
    }

    public void Launch(in RailShot shot,Signs allowed)
    {
        if(shot.Number<=last)return;
        last=shot.Number;
        Retire();
        Charge=0;
        var mask=Trim(allowed);
        if(mask==Signs.None || shot.Side is not (-1 or 1) || shot.Key==0 ||
           shot.Kind is <RailKind.Unit or >RailKind.Titan || !double.IsFinite(shot.Time) ||
           shot.Time<0 || tracked&&shot.Time<Clock-.4 || !Unit(shot.Axis) ||
           !Finite(shot.Origin) || !Finite(shot.Impact) || !(shot.Range>=RailControl.Near&&shot.Range<=RailControl.Far) ||
           Dot(shot.Impact-shot.Origin,shot.Axis)<=0 ||
           Cross(shot.Impact-shot.Origin,shot.Axis).LengthSquared()>.063f)return;
        Shot=shot;
        Allowed=mask;
    }

    public void Strike(in RailShot shot,ImpactKind material)
    {
        if(!Active||Shot!=shot||Material!=ImpactKind.None||(Allowed&Signs.Hit)==0)return;
        if(material is >=ImpactKind.Earth and <=ImpactKind.Track)Material=material;
    }

    // The physical owner alone may provide the endpoint. Never reconstruct
    // one from a hit point, an enemy, or a guessed distance. Neither a missing
    // ground observation nor a loss of permission can create a second event.
    internal bool Burrow(in GroundStrike site)
    {
        if(!Active||Site.Accepted||Allowed!=Signs.All||Material==ImpactKind.None||
           !site.Accepted||site.Serial!=Shot.Number||!Finite(site.Target)||!Finite(site.Entry)||
           !Finite(site.Centre)||!Unit(site.Forward)||MathF.Abs(site.Forward.Y)>.001f||
           DistanceSquared(site.Target,Shot.Impact)>.0025f||
           !(site.Length>0&&site.Length<=55.01f&&site.Width>0&&site.Width<40&&
             site.Radius>0&&site.Radius<40&&site.Depth>0&&site.Depth<=(site.Breach?6.281f:6f))||
           !(site.EntryDistance>=-.01f&&site.EntryDistance<=site.Length+.05f)||
           Abs(site.Across(site.Entry))>.10f||Abs(site.Across(site.Centre))>.10f||
           Abs(site.Along(site.Centre)-site.Length)>.10f||Dot(site.Forward,Shot.Axis)<.25f||
           Abs(site.Entry.Y-site.Target.Y)>48||Abs(site.Centre.Y-site.Entry.Y)>32||
           Dot(site.Entry-site.Target,Shot.Axis)<-.05f||
           Cross(site.Entry-site.Target,Shot.Axis).LengthSquared()>.16f)return false;
        Site=site;
        return true;
    }

    // Distance from the lip to the first point whose advancing pressure
    // reaches this ear. The ray is finite, so no crack beyond either end.
    internal static float First(in RailShot shot,Vector3 ear)
    {
        var to=ear-shot.Origin;
        return Math.Clamp(Dot(to,shot.Axis)-Cross(to,shot.Axis).Length()*tangent,0,shot.Range);
    }

    void Listen()
    {
        if((Allowed&Signs.Muzzle)!=0)
        {
            double arrival=Shot.Time+Distance(Shot.Origin,Eye)/(double)SoundSpeed;
            Report.Pass(Eye,Clock,arrival,Shot.Origin,207,1,.57f);
        }
        else Report=default;

        if(Allowed==Signs.All)
        {
            float s=First(Shot,Eye);
            var source=Shot.Origin+Shot.Axis*s;
            double t=Shot.Time+s/(double)RailControl.Speed+Distance(source,Eye)/(double)SoundSpeed;
            float blend=Math.Clamp(Min(s,Shot.Range-s)/16,0,1);
            Passage.Pass(Eye,Clock,t,source,77,.86f*blend,.22f);
        }
        else Passage=default;

        if(Hit)
        {
            double t=Shot.Time+Shot.FlightTime+Distance(Shot.Impact,Eye)/(double)SoundSpeed;
            Collision.Pass(Eye,Clock,t,Shot.Impact,141,1,.53f);
        }
        else Collision=default;

        if(Through)
        {
            double strike=Shot.Time+Shot.FlightTime+BreakTime+Distance(Site.Centre,Eye)/(double)SoundSpeed;
            Breakout.Pass(Eye,Clock,strike,Site.Centre,265,1,.78f);
        }
        else Breakout=default;
        float a=Report.Strength,b=Passage.Strength;
        float contact=Collision.Strength*(Through ? .42f:1);
        float c=Max(contact,Breakout.Strength);
        float energy=1-(1-a)*(1-b)*(1-c);
        var point=energy<=0?default:a>=b&&a>=c?Report.Source:b>=c?Passage.Source:Breakout.Strength>contact?Breakout.Source:Collision.Source;
        Pulse=new(a,b,c,energy,point);
    }

    public void Tick(double clock,Vector3 origin,Vector3 axis,Vector3 up,float charge,Vector3 eye,Signs allowedNow)
    {
        if(!double.IsFinite(clock)||clock<0||!Finite(eye)||!Finite(origin)||!Unit(axis)||!Unit(up)||
           Abs(Dot(axis,up))>.025f||!float.IsFinite(charge))
        {
            Clear();
            return;
        }
        if(tracked&&(clock<Clock||clock-Clock>.4))
        {
            // A new release delivered during a gap is allowed. Retire stale tails.
            if(clock<Clock||!Active||clock-Shot.Time>.4)Retire();
        }
        Clock=clock;
        tracked=true;
        Eye=eye;
        Origin=origin;
        Axis=Normalize(axis);
        Up=Normalize(up-Axis*Dot(axis,up));
        Charge=(allowedNow&Signs.Muzzle)!=0?Math.Clamp(charge,0,1):0;
        if(!Active)return;
        Allowed=Trim(Allowed&allowedNow);
        if(Allowed!=Signs.All)Site=default;
        Age=(float)(Clock-Shot.Time);
        if(Allowed==Signs.None||Age<-.0001f||Age>Life)
        {
            Retire();
            return;
        }
        Age=Max(0,Age);
        Charge=0;
        if((Allowed&Signs.Hit)==0)Material=ImpactKind.None;
        Listen();
    }
}
