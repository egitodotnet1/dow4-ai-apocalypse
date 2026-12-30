using System;
using System.Numerics;

namespace Princeps.Field;

// A navigation rectangle may contain cut corners, lakes or a reentrant map edge.
// Keep foot positions and the physical landing patch on the playable side of every boundary.
public sealed class WalkBoundary
{
    readonly Vector2[] points;
    public bool Valid {get;}
    public WalkBoundary(Vector2[] loop,Vector2 home)
    {
        points=loop==null?Array.Empty<Vector2>():(Vector2[])loop.Clone();
        if(points.Length<3 || points.Length>4096) return;
        double area=0;
        var a=points[^1];
        foreach(var b in points)
        {
            if(!float.IsFinite(b.LengthSquared())) return;
            area+=((double)a.X*b.Y-(double)b.X*a.Y);
            a=b;
        }
        if(Math.Abs(area)<32) return;
        Valid=Contains(home,.14f);
    }

    public bool Contains(Vector2 location,float radius)
    {
        if(points.Length<3 || !float.IsFinite(location.LengthSquared()+radius) || radius<0) return false;
        bool inside=false;
        var prev=points[^1];
        foreach(var p in points)
        {
            var edge=p-prev;
            float span=edge.LengthSquared();
            if(span<1e-10f) {prev=p;continue;}
            var delta=location-prev;
            var nearest=delta-edge*Math.Clamp(Vector2.Dot(delta,edge)/span,0,1);
            if(nearest.LengthSquared()<=radius*radius) return false;
            if((p.Y>location.Y)!=(prev.Y>location.Y) && delta.X<edge.X*(delta.Y/edge.Y))
                inside=!inside;
            prev=p;
        }
        return inside;
    }

    // Outside ordinary pathing a physical platform requires its own support. Terrain alone
    // cannot establish a bridge across a gap in the simulation's playable surface.
    public static bool Support(float terrain,float platform,float feet,float normal,bool routed,bool terrainCollider)
    {
        if(!float.IsFinite(terrain+platform+feet+normal) || normal<.69f || normal>1.001f) return false;
        float rise=platform-feet;
        if(rise>1.46f || rise< -3.18f || platform<terrain-.091f) return false;
        if(!routed && terrainCollider) return false;
        return terrainCollider || platform-terrain>.12f;
    }
}
