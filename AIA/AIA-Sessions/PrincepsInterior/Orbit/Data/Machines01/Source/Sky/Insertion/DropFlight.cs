using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// A single detached rider. The reference frame changes only once, at
// the open door. The ferry and the invitation no longer own this motion.
public struct DropFlight
{
    public const float Gravity=14.7f,Trim=5.3f,FillTime=.72f,PullAt=.98f;
    public static readonly Vector3 Breeze=new(.62f,0,-.53f);
    public long Life {get;}
    public long Section {get;}
    public int Side {get;}
    public Vector3 Origin {get;}
    public Vector3 Launch {get;}
    public Vector3 Feet {get;private set;}
    public Vector3 Velocity {get;private set;}
    public float Age {get;private set;}
    public float Inflation {get;private set;}
    public float DropKey {get;private set;}
    public bool Canopy=>Inflation>0;
    public float Weight=>Inflation*Inflation*(3-2*Inflation);
    public float Down=>Max(0,-Velocity.Y);
    // Advisory only. The landing queries and the roster own actual damage.
    public static float Cost(float impact)=>Max(0,impact-12.8f)*10;
    Vector3 travel;

    internal DropFlight(long life,long section,int side,Vector3 point,Vector3 velocity)
    {
        this=default;
        Life=life;
        Section=section;
        Side=side;
        Origin=Feet=point;
        Launch=Velocity=velocity;
    }

    static Vector3 Flat(Vector3 p)=>new(p.X,0,p.Z);
    static Vector3 Bound(Vector3 v,float limit)
    {
        float s=v.LengthSquared();
        return s<=limit*limit?v:v*(limit/Sqrt(s));
    }

    static bool Sane(Vector3 p)=>p.LengthSquared()<1e9f;
    // The host sweeps the previous feet to Feet against the previous and
    // current moving supports, then decides whether to stop this flight.
    // Loss of steering is allowed. It never pauses the fall or snaps it home.
    public bool Step(float dt,Dock goal,Vector3 wind,bool steer=true)
    {
        if(Life==0||!(dt>0&&dt<=.4f))return false;
        if(!Sane(wind))wind=Zero;
        wind=Bound(Flat(wind),8);
        steer&=Sane(goal.Feet)&&Sane(goal.Velocity);
        int n=(int)Ceiling(dt*120-.00001f);
        n=Math.Max(1,n);
        float step=dt/n;
        for(int i=0;i<n;i++)
        {
            var at=goal.Feet-goal.Velocity*((n-i)*step);
            Integrate(step,at,goal.Velocity,wind,steer);
        }
        return true;
    }

    void Integrate(float dt,Vector3 goal,Vector3 lead,Vector3 wind,bool steer)
    {
        Age+=dt;
        float room=steer?Max(0,Feet.Y-goal.Y):20;
        if(Side==1&&Age>=PullAt&&Origin.Y-Feet.Y>=6.6f)
            Inflation=Min(1,Inflation+dt/FillTime);
        float open=Weight;
        float clip=Canopy?38+27*open+15*Math.Clamp(1-room/7,0,1):Min(38,Age*30);
        DropKey=Math.Clamp(clip,DropKey,DropKey+dt*42);
        float drag=.33f+open*2.27f,grip=4.7f+open*4.5f;
        Vector3 v=Flat(Velocity);
        Vector3 input=Zero;
        if(steer&&room>0)
        {
            var aim=Flat(goal-Feet);
            var rate=Flat(lead);
            if(Side<0)
            {
                // With no cloth the only correction is limited air control
                // before contact. Integrate the same drag used below. A late
                // heading change by the city can still cost us the landing.
                float fall=Velocity.Y-lead.Y;
                float t=Max(.12f,(fall+Sqrt(fall*fall+2*Gravity*room))/Gravity);
                float carry=(1-Exp(-drag*t))/drag;
                input=(aim+rate*t-v*carry)/Max(.001f,t-carry);
            }
            else
            {
                // Follow the deck under the lines, including its turn.
                // Crosswind acts throughout deployment. The soldier can
                // trim against part of it once there is weight on the risers.
                var error=v-rate;
                input=rate+aim*1.62f-error*(.22f+.51f*open)-wind*(.67f*open);
            }
        }
        var desired=Bound(input,grip)+wind*open;
        float response=1-Exp(-dt*drag);
        var next=Lerp(v,desired,response);
        travel+=desired*dt+(v-desired)*(response/drag);
        float vertical=Velocity.Y,limit=56-(56-Trim)*open;
        if(vertical< -limit)
            vertical=Min(-limit,vertical+dt*(Gravity+12+open*33));
        vertical=Max(vertical,-57);
        travel.Y+=dt*(vertical-.5f*Gravity*dt);
        Velocity=next+UnitY*(vertical-Gravity*dt);
        Feet=Origin+travel;
    }
}
