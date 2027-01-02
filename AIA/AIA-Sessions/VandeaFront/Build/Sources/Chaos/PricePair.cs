// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
namespace Demeisen.Chaos;
internal static class PricePair {
    // Each exact fee came from an integer price in the original mod.
    internal static bool Valid(int quoted,float value){
        if(!float.IsFinite(value)||value<0||value>=100000||MathF.Floor(value*4)!=value*4)return false;
        int fallback=value==0?0:Math.Max(1,(int)(value+.5f));
        return quoted==fallback;
    }
}