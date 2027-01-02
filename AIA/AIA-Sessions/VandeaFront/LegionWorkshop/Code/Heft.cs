// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.Chaos;

// The existing combat controller owns both the attack clock and its single
// event. Spend the presentation time where the visible weapon travels farthest.
internal static partial class Heft {
    internal static float[] Match(Recipe model,Library lib){
        if(model.Key!="angron"||model.Bones!=99||lib.Parent.Length!=99||
            lib.Parent[51]!=35||lib.Parent[17]!=16||lib.Parent[73]!=72||lib.Parent[85]!=84)return null;
        var a=lib.Tracks[(int)ActionId.Strike];
        if(a==null||a.Count<35||a.Id!=ActionId.Strike)return null;
        return Map(a);
    }
    static bool Same(Track a,int length,float fps,Quaternion elbow,Quaternion wrist){
        if(a.Count!=length||MathF.Abs(a.Fps-fps)>.0001f)return false;
        return MathF.Abs(Quaternion.Dot(a.Data[15*99+34].Q,elbow))>.999998f&&
               MathF.Abs(Quaternion.Dot(a.Data[31*99+35].Q,wrist))>.999998f;
    }
    internal static float Time(float[] clock,float t,float duration){
        if(t<=0||t>=duration)return t;
        float f=t*((clock.Length-1)/duration);
        int index=Math.Min((int)f,clock.Length-2);
        return (clock[index]+(f-index)*(clock[index+1]-clock[index]))*duration;
    }
}
