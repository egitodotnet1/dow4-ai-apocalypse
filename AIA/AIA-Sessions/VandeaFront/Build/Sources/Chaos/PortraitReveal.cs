// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
namespace Demeisen.Chaos;

internal static class PortraitReveal{
    // Resolve a live display label only within the already verified XP interval.
    // One native label occurs twice. Never infer forward progress from it alone.
    internal static int Current(RankBook book,int before,int after,int shown,int prior,bool settled){
        if(book==null||before<1||after>RankBook.Last||after<before)return 0;
        if(settled)return after;
        if(prior<before||prior>after)prior=before;
        int found=0;
        for(int n=before;n<=after;n++){
            if(book.At(n).NativeLabel!=shown)continue;
            if(found!=0)return prior;
            found=n;
        }
        return found>prior?found:prior;
    }
}
