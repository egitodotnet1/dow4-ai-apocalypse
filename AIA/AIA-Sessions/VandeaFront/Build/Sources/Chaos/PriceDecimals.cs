// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// The native game formats ResourceCostViewModel._amount as a whole number.
// Change its visible text only when the model matches a real, fractional,
// undiscounted-in-battle Chaos quote for the local skirmish player.
using System;
using System.Collections.Generic;
using System.Globalization;
namespace Demeisen.Chaos;
internal sealed class PriceDecimals {
    readonly Dictionary<(bool power,int quarters),string> values=new();
    public int Count=>values.Count;

    static int Quarters(float amount) {
        if(!(amount>0&&amount<100000)||amount*4!=MathF.Floor(amount*4))return -1;
        int n=(int)(amount*4);
        return (n&3)==0?-1:n;
    }
    public void Add(bool power,float amount) {
        int q=Quarters(amount);
        if(q>0)values[(power,q)]=amount.ToString("0.##",CultureInfo.InvariantCulture);
    }
    public string Display(bool power,float raw,int rounded,string current) {
        int q=Quarters(raw);
        if(q<0||rounded!=(q+3)/4||!values.TryGetValue((power,q),out var exact)||current==exact)return null;
        if(!int.TryParse(current,NumberStyles.None,CultureInfo.InvariantCulture,out int visible)||visible!=rounded)return null;
        return exact;
    }
}
