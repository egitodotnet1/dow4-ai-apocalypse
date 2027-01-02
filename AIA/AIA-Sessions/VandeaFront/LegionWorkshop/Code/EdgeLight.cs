// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
using static System.MathF;
namespace Demeisen.Chaos;

internal sealed partial class BladeGlow {
    // Both blades share the same three palettes and the existing single effects atlas.
    // Keep the metal and its markings readable between the two passes.
    internal BladeGlow(int count){
        Points=new Vector3[count];
        for(int i=0;i<history.Length;i++)history[i]=new Vector3[count];
        (color,hot,shade,lifetime)=(0xac65ec,0xfbf2ff,0x682092,.159f);
    }
    internal float Sweep(float now,float scale,float strength){
        foreach(var p in Points)if(!Lines.Valid(p)){Break();return 0;}
        return Trace(now,strength,scale);
    }
    internal void Polish(Lines g,float now,float power,float scale){
        if(entries<2||power<.026f)return;
        Veil(g,now,power,scale,g.Count+2730);
        int tip=Points.Length-1;
        for(int j=2;j<=tip;j++){
            float k=(float)(j-1)/(tip-1);
            float t=power*(.28f+.72f*k);
            g.Strip(LightForm.Needle,color,Points[j-1],Points[j],.62f*scale,.62f*scale,.43f*t);
            g.Strip(LightForm.Needle,hot,Points[j-1],Points[j],.067f*scale,.067f*scale,1.35f*t);
        }
        // Thin specular line behind the tip of the moving bevel. This is
        // sampled history and never projects past the current reach.
        for(int j=0;j<entries-1;j++){
            int a=Back(j),b=Back(j+1);
            float f=1-(now-times[a])/lifetime;
            if(f<=.025f)break;
            var u=Vector3.Lerp(history[a][tip-1],history[a][tip],.31f);
            var v=Vector3.Lerp(history[b][tip-1],history[b][tip],.31f);
            g.Strip(LightForm.Needle,hot,u,v,.066f*scale,.066f*scale,power*f*f);
            g.Strip(LightForm.Needle,color,history[a][tip],history[b][tip],.28f*scale,.28f*scale,1.46f*power*f*f);
        }
        g.Star(LightForm.White,hot,Points[tip],.61f*scale,.85f*power);
    }
}
