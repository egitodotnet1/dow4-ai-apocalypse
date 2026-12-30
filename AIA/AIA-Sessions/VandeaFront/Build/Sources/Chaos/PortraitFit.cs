// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
namespace Demeisen.Chaos;

// UVs are measured from the lower left. TargetWidth/Height are fractions
// of the parent, with a centered, opaque backing behind the painted area.
internal readonly record struct PortraitFit(float U,float V,float Width,float Height,float TargetWidth,float TargetHeight){
    internal static PortraitFit At(float aspect,bool dies,bool full=false){
        if(!float.IsFinite(aspect)||aspect<=0)throw new ArgumentOutOfRangeException(nameof(aspect));
        if(full)return new(0,0,1,1,Math.Min(1f,1f/aspect),Math.Min(1f,aspect));
        if(!dies){
            const float ratio=372f/618f;
            float w=Math.Min(1,aspect/ratio),h=Math.Min(1,ratio/aspect);
            return new((1-w)*.5f,1-h,w,h,1f,1f);
        }
        // Keep both horn tips, all teeth and the lower jaw in frame.
        const float pivot=529f,available=2*pivot,wide=1068f,high=750f;
        float span=Math.Clamp(aspect*high,678f,available);
        float nativeAspect=span/high;
        return new((pivot-span*.5f)/wide,0f,span/wide,1f,
                   Math.Min(1f,nativeAspect/aspect),Math.Min(1f,aspect/nativeAspect));
    }
}
