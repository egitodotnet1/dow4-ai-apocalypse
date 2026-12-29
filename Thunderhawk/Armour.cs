// Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;

namespace DoW4UAPort;

// Colour matching for the two pinned converted aircraft albedos. Alpha, HDRP masks, normals,
// emission and mesh data are independent of this transfer.
internal static class Armour
{
    static int Clamp(int n)=>Math.Clamp(n,0,255);
    static int Channel(int c,int shift)=>(c>>shift)&255;
    static int Shade(int dye,int light,int baseLight)
    {
        int Value(int c)=>Clamp((c*light+baseLight/2)/baseLight);
        return (Value(Channel(dye,16))<<16)|(Value(Channel(dye,8))<<8)|Value(dye&255);
    }
    internal static int Map(int r,int g,int b,int[] colours)
    {
        int source=(r<<16)|(g<<8)|b;
        // Narrow old gold edging. Omit red navigation lamps and cold engine light.
        if(r>=56&&r>g&&g*10>=r*6&&g*10<r*10&&g>b*1.5&&b*2<r)
            return Shade(colours[2],r,208);
        int high=Math.Max(r,Math.Max(g,b)),low=Math.Min(r,Math.Min(g,b));
        if(low<12||high>84||high-low>12)return source;
        int l=(r*54+g*183+b*19+128)>>8;
        // Dark blue-grey slabs are armour. Warm recessed panels take the secondary colour.
        if(l<18||l>72)return source;
        int layer=r>b+3?1:0;
        return Shade(colours[layer],l,42);
    }
}
