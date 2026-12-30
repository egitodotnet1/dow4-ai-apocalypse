using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Local steel plates use their actual disc and two independent sight lines. A barrel
// behind the wall never inherits the shoulder camera's clear view past that wall.
public sealed partial class Runner
{
    public bool TestDisc(Shot shot,Vector3 centre,Vector3 normal,float radius,ref float nearest,
                         out Shot contact,out float error)
    {
        contact=default;error=float.PositiveInfinity;
        if(!(radius>0 && nearest>0) || !float.IsFinite(centre.LengthSquared()+normal.LengthSquared()+
            shot.From.LengthSquared()+nearest+radius) || Math.Abs(normal.LengthSquared()-1)>.003f) return false;
        float dot=Dot(normal,Forward);
        if(Math.Abs(dot)<.0001f) return false;
        float along=Dot(centre-SightOrigin,normal)/dot;
        if(along<.01f || along>nearest) return false;
        var at=SightOrigin+Forward*along;
        error=Distance(at,centre);
        if(error>radius || field.Reach(SightOrigin,Forward,along,0)+.001f<along)return false;
        var line=at-shot.From;
        if(Dot(line,Forward)<.05f)return false;
        float distance=line.Length();
        var dir=line/distance;
        if(field.Reach(shot.From,dir,distance,0)+.001f<distance)return false;
        contact=new(shot.From,dir,at,shot.Sequence);
        nearest=along;
        return true;
    }
}
