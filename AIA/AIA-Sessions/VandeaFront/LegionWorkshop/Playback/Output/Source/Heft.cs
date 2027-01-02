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
    // Accelerate the visible edge through its measured beat. The offset
    // and its derivative vanish at the window edges. At most 7.25 ms.
    static float Accent(float t,float beat){
        float d=t-beat,u=d/.110f;
        if(MathF.Abs(u)>=1f)return 0f;
        float a=1f-u*u;
        return .23f*d*a*a;
    }
    static float AccentTime(float[] clock,float t){
        if(ReferenceEquals(clock,Swing0))return t+Accent(t,0.8734f)+Accent(t,1.5477f);
        if(ReferenceEquals(clock,Swing1))return t+Accent(t,0.8957f)+Accent(t,1.5612f)+Accent(t,2.4263f);
        if(ReferenceEquals(clock,Swing2))return t+Accent(t,0.7936f)+Accent(t,2.4807f)+Accent(t,2.8236f);
        if(ReferenceEquals(clock,Swing3))return t+Accent(t,2.2550f)+Accent(t,2.6221f);
        if(ReferenceEquals(clock,Swing4))return t+Accent(t,0.3230f)+Accent(t,0.6727f)+Accent(t,1.6580f);
        return t;
    }
    internal static float Time(float[] clock,float t,float duration){
        if(t<=0||t>=duration)return t;
        float f=AccentTime(clock,t)*((clock.Length-1)/duration);
        int index=Math.Min((int)f,clock.Length-2);
        return (clock[index]+(f-index)*(clock[index+1]-clock[index]))*duration;
    }
}
