using System;
using System.Numerics;

namespace Princeps.Transit;

internal static class Dune
{
    // Continuous mirrored folds, applied once on shared vertices. The 8192 px
    // native atlas has a deliberate black margin around the authored field.
    // Sample inside the sand patch and leave 56 px of margin on each edge.
    static float Fold(float v)
    {
        float t = v/403;
        return MathF.Abs(t-2*MathF.Floor(t*.5f)-1)-.5f;
    }

    internal static Vector2 Uv(Vector3 p)
    {
        float x=p.X, y=p.Y, z=p.Z;
        float a=.835f*x+.55f*z+.255f*y+66*MathF.Sin(.0061f*z+.003f*x)+21*MathF.Sin(.015f*x-.011f*z);
        float b=.835f*z-.55f*x-.4f*y+47*MathF.Sin(.0057f*x-.0031f*z)+29*MathF.Sin(.011f*z+.006f*x);
        return new Vector2(.54345703125f+.119f*Fold(a),.30322265625f+.119f*Fold(b));
    }
}
