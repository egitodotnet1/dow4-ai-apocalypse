using System;
using System.Collections.Generic;
using System.Numerics;

namespace Princeps.Field;

// The donor has a hilt and empty scabbard. Build only the missing exposed
// blade, aligned to the oval guard and sized to the scabbard's inner space.
public sealed class Stiletto
{
    public readonly List<Vector3> Points=new();
    public readonly List<Vector3> Normals=new();
    public readonly List<Vector2> UV=new();
    public readonly List<int> Flat=new(),Edge=new(),Fuller=new();
    public Stiletto()
    {
        // Longitudinal slices, including a ricasso, shallow fuller, and point.
        float[] z={.063f,.079f,.094f,.106f,.244f,.306f,.359f,.386f,.399f};
        float[] w={.019f,.019f,.0186f,.0182f,.0175f,.0162f,.0118f,.0058f,.00015f};
        float[] x={-.993f,-.793f,-.38f,-.26f,.26f,.38f,.793f,.993f};
        float[] h={.0002f,.0035f,.00465f,.00389f,.00389f,.00465f,.0035f,.0002f};
        Vector3 At(int i,int j,float s)
        {
            float u=x[j];
            float height=h[j];
            if(i<2 && MathF.Abs(u)>.8f) height=.0027f;
            if(i<3 && MathF.Abs(u)<.30f) height=.00465f;
            return new(-s*height*Math.Min(1,w[i]/.015f),u*w[i],z[i]);
        }
        for(int i=0;i+1<z.Length;i++)
        {
            for(int side=-1;side<=1;side+=2)
                for(int j=0;j+1<x.Length;j++)
                {
                    var list=j==0 || j==6?Edge:j==3 && i>1?Fuller:Flat;
                    var a=At(i,j,side);var b=At(i,j+1,side);
                    var c=At(i+1,j+1,side);var d=At(i+1,j,side);
                    if(side>0)Face(a,d,c,b,list);
                    else Face(a,b,c,d,list);
                }
            Face(At(i,0,1),At(i,0,-1),At(i+1,0,-1),At(i+1,0,1),Edge);
            Face(At(i,7,-1),At(i,7,1),At(i+1,7,1),At(i+1,7,-1),Edge);
        }
        for(int j=0;j+1<x.Length;j++)
        {
            Face(At(0,j,1),At(0,j+1,1),At(0,j+1,-1),At(0,j,-1),Flat);
            int l=z.Length-1;
            Face(At(l,j,-1),At(l,j+1,-1),At(l,j+1,1),At(l,j,1),Edge);
        }
    }

    void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 d,List<int> indices)
    {
        var normal=Vector3.Normalize(Vector3.Cross(b-a,c-a));
        int n=Points.Count;
        foreach(var p in new[]{a,b,c,d})
        {
            Points.Add(p);Normals.Add(normal);
            UV.Add(new(p.Y*9+.5f,p.Z*3));
        }
        indices.AddRange(new[]{n,n+1,n+2,n,n+2,n+3});
    }
}
