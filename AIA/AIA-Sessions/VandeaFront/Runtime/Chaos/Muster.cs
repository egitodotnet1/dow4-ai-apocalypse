// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
namespace Demeisen.Chaos;

// The first page is zero. Negative page belongs to the normal reward view.
internal static partial class Muster {
    internal const int PerPage=6;
    internal sealed record Step(string Verb,string Name,string Context,string Price);
    internal sealed record Route(string Title,int Rank,string Total,ushort[] Order) {
        internal int Pages=>(Order.Length+PerPage-1)/PerPage;
        internal int Page(int requested)=>Math.Clamp(requested,0,Pages-1);
        internal int Count(int page)=>Math.Min(PerPage,Order.Length-Page(page)*PerPage);
        internal Step At(int page,int row){
            if((uint)row>=Count(page))throw new ArgumentOutOfRangeException(nameof(row));
            return Entries[Order[Page(page)*PerPage+row]];
        }
    }
    internal static Route For(string key)=>key!=null&&Plans.TryGetValue(key,out var value)?value:null;
    internal static int Height(string text,int count)=>count<=4?(text.Length>86?68:text.Length>39?47:30):
        text.Length>86?60:text.Length>39?43:24;
}
