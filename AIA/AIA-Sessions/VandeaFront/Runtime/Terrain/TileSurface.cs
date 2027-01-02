// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
namespace NorthVandea;

// The native height sampler is bilinear. Sampling the 561-square render grid as
// a texture directly can cut over 28 cm off a convex diagonal. Subdivide each
// original triangle exactly. Physics gains precision without any more draw faces.
internal static class TileSurface {
    internal const int Native=561,Split=4,Size=(Native-1)*Split+1;
    internal static float[] Transfer(float[] data,float low,float span) {
        if(data==null||data.Length!=Native*Native||!float.IsFinite(low)||
           !float.IsFinite(span)||span<=0)throw new InvalidDataException("Terrain dimensions");
        foreach(var a in data)
            if(!float.IsFinite(a)||a<low||a>low+span)throw new InvalidDataException("Clipped terrain");
        float[] image=new float[Size*Size];
        float mult=.5f/span;
        for(int j=0;j<Size;j++){
            int z=Size-1-j,n=Math.Min(Native-2,z/Split);
            float v=(z-n*Split)*(1f/Split);
            int at=j*Size;
            for(int k=0;k<Native-1;k++){
                int a=k*Native+n;
                float x=data[a],east=data[a+Native],south=data[a+1],diag=data[a+Native+1];
                int count=k==Native-2?Split+1:Split;
                for(int i=0;i<count;i++){
                    float u=i*(1f/Split);
                    float y=u+v<=1f?x+(east-x)*u+(south-x)*v:
                        diag+(south-diag)*(1-u)+(east-diag)*(1-v);
                    image[at++]=(y-low)*mult;
                }
            }
        }
        return image;
    }
}
