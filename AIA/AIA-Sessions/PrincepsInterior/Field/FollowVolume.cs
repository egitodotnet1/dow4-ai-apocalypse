using System;

namespace Princeps.Field;

public static class FollowVolume
{
    // At the midpoint between neighbouring probes the cross section still covers r.
    public static (int Pieces,float Radius) Cover(float axis,float r)
    {
        if(!float.IsFinite(axis+r) || axis<0 || axis>6 || r<.035f || r>1.5f)
            throw new ArgumentException("Body size");
        int count=Math.Max(1,(int)MathF.Ceiling(axis/(r*.66f)));
        float half=.5f*axis/count;
        return (count,MathF.Sqrt(r*r+half*half)+.0002f);
    }
}
