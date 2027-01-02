// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
namespace Demeisen.Chaos;

// Coordinates in this fit are screen pixels, measured from the top left.
// Test against the entire outer graphic including the shadow.
internal readonly record struct CrestSpace(float X,float Y,float OuterSpan) {
    internal const float Extent=571f; // extremities −293.5 and +277.5 in the authored canvas
    internal const float CentreOffset=8f;
    internal bool Within(float left,float top,float right,float bottom){
        float half=OuterSpan*.5f;
        return float.IsFinite(left)&&float.IsFinite(top)&&float.IsFinite(right)&&float.IsFinite(bottom)
            &&half>0&&X-half>=left&&Y-half>=top&&X+half<=right&&Y+half<=bottom;
    }
    internal bool Place(float originX,float originY,float px,float py,float height,out float x,out float y,out float sx,out float sy){
        x=y=sx=sy=0;
        if(!float.IsFinite(px)||!float.IsFinite(py)||px<.0001f||py<.0001f)return false;
        sx=OuterSpan/(px*Extent);
        sy=OuterSpan/(py*Extent);
        x=(X-originX)/px;
        y=(height-Y-originY)/py+CentreOffset*sy;
        return float.IsFinite(x)&&float.IsFinite(y)&&float.IsFinite(sx)&&float.IsFinite(sy)&&sx>0&&sy>0;
    }
    internal static bool Fit(float width,float height,float centreX,float titleEdge,out CrestSpace fit){
        fit=default;
        static bool Finite(float x)=>float.IsFinite(x);
        if(!Finite(width)||!Finite(height)||!Finite(centreX)||!Finite(titleEdge)||
           width<320||height<180||titleEdge<0||titleEdge>height)return false;
        float scale=Math.Min(width/1600f,height/900f);
        float breathing=Math.Max(5f,14f*scale);
        float top=Math.Max(breathing,height*.037f);
        float bottom=titleEdge-breathing;
        float span=Math.Min(154f*scale,Math.Min(bottom-top,2f*(Math.Min(width-centreX,centreX)-breathing)));
        if(!Finite(span)||span<Math.Max(32f,88f*scale))return false;
        fit=new CrestSpace(centreX,bottom-span*.5f,span);
        return true;
    }
}
