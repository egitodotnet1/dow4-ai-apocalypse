using System;
using System.Collections.Generic;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class Model
{
    void WristBand(List<Vertex> mesh,List<int> indices,int wrist)
    {
        int elbow=wrist-1;
        var center=Pivot[wrist];
        var axis=Normalize(Pivot[elbow]-center);
        var left=Normalize(Cross(axis,UnitZ));
        var across=Normalize(Cross(left,axis));
        // Closely spaced rolled edges and two stitched straps. Keep local wrist rotation independent.
        var rings=new (float at,float radius,int row)[]{
            (12,27,2),(15,34,2),(19,37,7),(21,38,4),(23,39,2),(26,39,1),
            (29,40,3),(32,40,1),(35,41,1),(38,42,5),(40,42,2),(48,46,1),
            (50,47,6),(52,47,1),(61,49,1),(65,51,5),(69,51,7),(72,50,2),(82,45,2),(89,40,2)};
        const int count=32;
        for(int j=1;j<rings.Length;j++)
        {
            var a=rings[j-1];var b=rings[j];
            float slope=(b.radius-a.radius)/(b.at-a.at);
            int start=mesh.Count;
            for(int k=0;k<=count;k++)
            {
                float u=(float)k/count,theta=u*2*MathF.PI;
                var radial=left*(MathF.Cos(theta)*.942f)+across*MathF.Sin(theta);
                var n=Normalize(radial-axis*slope);
                for(int h=0;h<2;h++)
                {
                    var r=h==0?a:b;
                    var at=center+(axis*r.at+radial*r.radius)*.001f;
                    mesh.Add(new(at,n,GloveCloth.UV(b.row,u,h),new[]{elbow,0,0,0},new[]{1f,0,0,0}));
                }
                if(k==0)continue;
                int i=start+(k-1)*2;
                indices.AddRange(new[]{i,i+1,i+2,i+2,i+1,i+3});
            }
        }
    }
}
