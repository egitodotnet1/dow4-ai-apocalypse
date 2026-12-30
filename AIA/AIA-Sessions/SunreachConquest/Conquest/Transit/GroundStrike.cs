using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// The authorized contact is at Target. Length and EntryDistance are signed
// distances on the horizontal shot axis. The three points themselves include
// height. No gun query, unobserved vehicle or new damage decision lives here.
internal readonly record struct GroundStrike(int Serial,Vector3 Target,Vector3 Entry,Vector3 Centre,
    Vector3 Forward,float Length,float Radius,float Width,float Depth,bool Accepted)
{
    internal bool Breach {get;init;}=false;
    internal Vector3 Lateral=>new(Forward.Z,0,-Forward.X);
    internal float EntryDistance=>Dot(Entry-Target,Forward);
    internal Vector3 Point(float along,float across)=>Target+along*Forward+across*Lateral;
    internal float Along(Vector3 p)=>Dot(p-Target,Forward);
    internal float Across(Vector3 p)=>Dot(p-Target,Lateral);
}

internal sealed partial class Sand
{
    internal GroundStrike Strike {get;private set;}
    internal float Before(float x,float z)=>Terrain(x,z)-Fraction*Displacement(x,z);
    internal float Resting(float x,float z)=>Terrain(x,z)+(1-Fraction)*Displacement(x,z);
    // The first crossing is an actual terrain triangle. A nearly horizontal
    // round that clears a ledge must never create a floating indentation.
    bool Contact(in RailShot shot,Vector3 forward,out Vector3 entry)
    {
        entry=default;
        if(shot.Axis.Y>=-.005f)return false;
        float flat=Dot(shot.Axis,forward);
        if(flat<.25f)return false;
        var origin=shot.Impact;
        float limit=50/flat;
        float t=Earth.Trace(origin,shot.Axis,limit,0);
        if(!(t>=0&&t<limit))return false;
        var p=origin+shot.Axis*t;
        float h=Terrain(p.X,p.Z);
        if(!float.IsFinite(h)||Abs(h-p.Y)>.04f||h<-49)return false;
        entry=new(p.X,h,p.Z);
        return true;
    }

    // A moved vertex touches the neighbouring painted triangles. The native
    // height patch may interpolate up to one further terrain sample.
    internal const float NativeReach=1.5f;
    internal static bool AwayFromFooting(float x,float z,float cx,float cz,float ex,float ez)
    {
        if(!float.IsFinite(x+z+cx+cz+ex+ez)||ex<0||ez<0)return false;
        float dx=Max(0,Abs(x-cx)-ex-Spacing-NativeReach);
        float dz=Max(0,Abs(z-cz)-ez-Spacing-NativeReach);
        return dx*dx+dz*dz>10.05f*10.05f;
    }
    internal bool FreeDeposit(float x,float z)=>Abs(x)<895&&x*x+z*z>=170*170&&
        (ClearLane==null||ClearLane(x,z));

    // The recorded west hit lies short of the lip of a canyon. Keep the
    // centre on the same flat as the target and reserve the shoulder. A
    // protected site may shorten the cut or veto it altogether.
    bool Landing(Vector3 target,Vector3 forward,Vector3 entry,out Pit pit,out float reach)
    {
        pit=default;reach=0;
        float allowed=50;
        float floor=Terrain(target.X,target.Z);
        var side=new Vector3(forward.Z,0,-forward.X);
        for(int k=0;k<=66;k++)
        {
            var p=target+k*forward;
            float delta=Abs(Terrain(p.X,p.Z)-floor);
            bool shelf=delta>.36f;
            if(!shelf&&k>4)
            {
                for(int i=-1;i<=1;i+=2)
                {
                    var q=p+side*(9.4f*i);
                    if(Abs(Terrain(q.X,q.Z)-floor)>.73f){shelf=true;break;}
                }
            }
            if(!shelf)continue;
            allowed=Min(allowed,k-20f);
            break;
        }
        if(allowed<Max(27.5f,Dot(entry-target,forward)+2.5f))return false;
        reach=allowed;
        var centre=target+reach*forward;
        centre.Y=Terrain(centre.X,centre.Z);
        if(!float.IsFinite(centre.Y)||Abs(centre.X)>898||centre.X*centre.X+centre.Z*centre.Z<166*166)
            return false;
        pit=new Pit(last,centre,forward,3.18f);
        for(int i=0;i<Excavations;i++)
        {
            var d=scars[i].Centre-centre;
            if(d.X*d.X+d.Z*d.Z<69*69)return false;
        }
        if(Allowed!=null&&!Allowed(pit))return false;
        for(int k=0;k<=reach;k+=2)
        {
            var p=target+k*forward;
            if(!FreeDeposit(p.X,p.Z)||Walls.Trace(new Vector3(p.X,floor+5,p.Z),-UnitY,10,3.88f)<9.999f)
                return false;
        }
        return true;
    }

    // Only displaced material runs out of the wreck. The shell itself stays
    // above the original surface until Entry. A shallow drag opens into the
    // deeper, widening throat as the round passes through the sand.
    static float Channel(float run,float side,float entry,float reach)
    {
        if(run<=3||run>reach)return 0;
        float f=Ease(3,reach,run);
        float bed=Ease(Max(4,entry-7),Min(entry+9,reach),run);
        float jet=3.21f+f*5.44f;
        float offset=side+.41f*Sin(.33f*run)+.24f*Cos(.913f*run+.27f*side);
        float width=Abs(offset)/jet;
        float grit=Ease(3,10,run);
        // Deposit a little dirt on each bank. Keep a clean path into the
        // bowl for a dismounted soldier or a vehicle approaching from behind.
        float lip=.105f*Exp(-8.4f*(width-1.11f)*(width-1.11f))*f;
        float gorge=(.193f+.234f*f+.342f*bed)*Max(0,1-width*width);
        return grit*(gorge-lip);
    }
}
