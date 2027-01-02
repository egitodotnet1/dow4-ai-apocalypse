// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
namespace Demeisen.Chaos;

// The helper accepts a bare identifier or a producer prefix with ":" or "_".
// Resolve the rightmost complete namespace, never just a shared name suffix.
internal static class CardId {
    internal static string Resolve<T>(string identifier,Dictionary<string,T> table){
        if(string.IsNullOrEmpty(identifier)||table==null)return null;
        if(table.ContainsKey(identifier))return identifier;
        int i=Math.Max(identifier.LastIndexOf("unit_",StringComparison.Ordinal),
                       identifier.LastIndexOf("res_",StringComparison.Ordinal));
        if(i<=0||identifier[i-1] is not ('_' or ':'))return null;
        string key=identifier[i..];
        return table.ContainsKey(key)?key:null;
    }
}
