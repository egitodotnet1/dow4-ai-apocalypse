using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public interface IObstacle
{
    // The requested XZ must be inside the battlefield. A top is physical geometry, not a pathing hole.
    bool Top(Vector3 at,float limit,out float height);
    bool Sweep(Vector3 from,Vector3 to,float body,float width);
    bool Headroom(Vector3 from,float oldHeight,float newHeight,float width);
}

public sealed partial class Runner
{
    public float Radius=>Body switch { FrameClass.Augmented=>Footwork.Radius, FrameClass.Marine=>.438f, _=>.335f };
    public float Height=>(1.82f-DuckDepth*Crouch)*BodyScale;
    public int Vaults {get;private set;}
    public int Drops {get;private set;}
    public bool LowRoof {get;private set;}
    float ledgeCrest;
    Vector3 lip;
    public float Plant
    {
        get
        {
            if(!Climbing) return 0;
            float t=1-climb/climbLength;
            return Ease(Math.Clamp(t/.14f,0,1))*Ease(Math.Clamp((.61f-t)/.31f,0,1));
        }
    }
    public Vector3 LeftPlantTarget=>ToBody(lip);
    float edgeJump;

    void Shape(bool low,float dt)
    {
        float desired=Approach(Crouch,low?1:0,dt*(skid>0?8.5f:5.4f));
        LowRoof=false;
        if(desired<Crouch && !sharedFloor.HasValue && field is IObstacle wall &&
           !wall.Headroom(Foot,Height,(1.82f-DuckDepth*desired)*BodyScale,Radius*.80f))
        {
            LowRoof=true;
            return;
        }
        Crouch=desired;
    }

    // Distinguish a walkable step with a level top from a continuous, too-steep face.
    bool Grade(Vector3 displacement,float rise)
    {
        if(MathF.Abs(rise)<.000001f || !Grounded) return true;
        float distance=displacement.Length();
        if(distance<1e-5f) return true;
        float limit=MathF.Tan(Limits.FloorAngle*Rad);
        if(MathF.Abs(rise)<=distance*limit+.00001f) return true;
        var dir=displacement/distance;
        var next=Foot+displacement;
        bool hasFront=field.Ground(next+dir*.13f,out float front);
        bool hasRear=field.Ground(Foot-dir*.13f,out float rear);
        float y=Floor+rise;
        bool flatTop=hasFront && MathF.Abs(front-y)<.09f;
        bool flatBase=hasRear && MathF.Abs(Floor-rear)<.09f;
        if(flatTop && (flatBase || Math.Abs(rise)>.135f)) return true;
        if(hasFront && (front-y)*rise>0 && MathF.Abs(front-y)>.13f*limit+.001f) return false;
        if(!hasFront || !hasRear) return false;
        return MathF.Abs(front-rear)<=(distance+.26f)*limit+.003f;
    }

    bool CanTravel(Vector3 candidate,float floor)
    {
        if(sharedFloor.HasValue) return true;
        float change=floor-Floor;
        if(!Grade(candidate-Foot,change)) return false;
        if(field is not IObstacle wall) return true;
        // Shorten the lower sweep by the available auto-step. Standing clearance is checked at the top.
        float stair=Math.Min(Limits.Step,Height*.38f);
        var from=Foot+UnitY*stair;
        var to=new Vector3(candidate.X,Math.Max(candidate.Y,floor)+stair,candidate.Z);
        return wall.Sweep(from,to,Height-stair,Radius*.76f);
    }

    void StepOff()
    {
        Grounded=false;
        AirCount=0;
        vertical=0;
        JumpLock=0;
        edgeJump=.085f;
        Drops++;
    }

    public string LastClimb {get;private set;}="none";
    public float LastLip {get;private set;}
    public float LastRise {get;private set;}
    bool StopVault(string state)
    {
        LastClimb=state;
        return false;
    }
    // Both ends must be legal. The left hand plants only after all three capsule sweeps pass.
    bool Vault(Vector3 direction,ITraverse scene)
    {
        LastLip=LastRise=0;
        LastClimb="no lip";
        if(field is not IObstacle obstacle || !Grounded || sharedFloor.HasValue || Loading || Dodging)
            return StopVault("ineligible");
        float height=1.82f*BodyScale;
        float width=Radius*.74f;
        float top=Foot.Y;
        float front=0;
        for(int j=1;j<=16;j++)
        {
            float span=.14f*j;
            Vector3 p=Foot+direction*span;
            if(obstacle.Top(p,gait.Climb+.06f,out var cap) && cap>Foot.Y+.26f)
            {
                LastRise=cap-Foot.Y;
                if(!float.IsFinite(cap) || LastRise>gait.Climb) return StopVault("too tall");
                if(front==0) LastLip=front=span;
                if(front>1.03f) return StopVault("out of reach");
                LastClimb="no landing";
                top=Math.Max(top,cap);
                continue;
            }
            if(front==0 || span-front<width+.14f) continue;
            var exit=p+direction*(width+.055f);
            if(!field.Ground(exit,out float y) || !float.IsFinite(y) || y-Foot.Y>gait.Climb || Foot.Y-y>.9f) continue;
            exit.Y=y;
            var crest=Foot+UnitY*(top-Foot.Y+.106f);
            var landing=new Vector3(exit.X,crest.Y,exit.Z);
            if(!scene.Clearance(Foot,crest,height,width)) return StopVault("above feet");
            if(!scene.Clearance(crest,landing,height,width)) { LastClimb="above lip";continue; }
            if(!scene.Clearance(landing,exit,height,width) || !scene.Clearance(exit,exit,height,width))
            {
                LastClimb="landing blocked";
                continue;
            }
            if(!Spend(Limits.JumpCost)) return StopVault("exhausted");
            MarkLip(direction,front,top);
            StartLift(exit,top+.106f,.345f+span*.125f+.095f*(top-Foot.Y));
            Vaults++;
            LastClimb="over";
            return true;
        }
        return false;
    }

    void MarkLip(Vector3 direction,float distance,float top)
    {
        lip=Foot+direction*(distance+.015f)-Transform(UnitX*.203f,Facing);
        lip.Y=top+.075f;
    }

    void StartLift(Vector3 landing,float crest,float duration)
    {
        ledgeCrest=crest;
        climbFrom=Foot;
        climbGoal=landing;
        climb=climbLength=duration;
        buffer=vertical=skid=trigger=0;
        Speed=Zero;
        Run=0;
        Climbs++;
    }
}
