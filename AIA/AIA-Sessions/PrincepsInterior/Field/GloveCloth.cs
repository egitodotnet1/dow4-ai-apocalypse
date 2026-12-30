using System;
using System.Numerics;

namespace Princeps.Field;

// One owned sRGB atlas shared by all fitted gloves. Gutter pixels keep the relief of the
// woven cuff away from the plain leather. No new draw call or change to a donor texture.
public static class GloveCloth
{
    public const int Size=512;
    public static Vector2 UV(int row,float u,float v)=>
        new(u,(row+.14f+.72f*Math.Clamp(v,0,1))/8f);

    public static byte[] Weave()
    {
        (int r,int g,int b)[] textile={
            (49,51,62),    // flexible leather
            (41,44,55),    // woven inner surface
            (29,31,39),    // seams and recessed rubber
            (72,78,92),    // articulated outer panels
            (83,80,74),    // brushed clasp edge
            (44,42,50),    // dark welt
            (65,69,81),    // waxed thread
            (60,65,79)     // raised knuckles
        };
        int n=Size;
        byte[] buffer=new byte[n*n*4];
        var random=new Random(15436);
        for(int row=0;row<8;row++)
        {
            var (r,g,b)=textile[row];
            for(int y=0;y<n/8;y++)
            {
                int stripe=random.Next(-3,4);
                for(int x=0;x<n;x++)
                {
                    int warp=(x+y)%8,weft=(x-y+64)%8;
                    int nap=warp<2?8:warp==3?-9:weft<2?6:weft==3?-8:0;
                    int fiber=((x/4+y/4)&1)!=0?warp:weft;
                    int grain=random.Next(-6,7);
                    int light=row switch {
                        0=>grain+stripe/2+(int)(3.6f*MathF.Sin(x*.85f+MathF.Sin(y*.68f))),
                        1=>nap+grain/2,
                        2=>stripe/2+grain/3-(x%13==3?5:0),
                        4 or 7=>stripe+grain/2+(y%23==0?3:0),
                        _=>nap+grain/2+fiber-3
                    };
                    int j=4*(n*(row*n/8+y)+x);
                    buffer[j]=(byte)(r+light);
                    buffer[j+1]=(byte)(g+light);
                    buffer[j+2]=(byte)(b+light);
                    buffer[j+3]=255;
                }
            }
        }
        return buffer;
    }
}
