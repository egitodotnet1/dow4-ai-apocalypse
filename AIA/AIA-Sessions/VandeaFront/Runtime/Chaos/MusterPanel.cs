// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using TMPro;
using UnityEngine;
namespace Demeisen.Chaos;

// Draw only after a real click in the current rank book. Reuse its owner,
// font, colour palette and click lifetime. No Update and no input hooks.
internal static partial class RankPanel {
    static int routePage=-1;
    static void RoutePane(Transform panel,Muster.Route plan){
        routePage=plan.Page(routePage);
        int page=routePage;
        Label(panel,plan.Title,710,129,694,37,23,Gold,TextAlignmentOptions.MidlineLeft,true);
        string price=plan.Total.Length>0?"    •    Base cost   "+plan.Total:"";
        Label(panel,$"Rank {plan.Rank}    •    {plan.Order.Length} "+(plan.Order.Length==1?"step":"steps")+price,
              710,168,694,27,17,Warm);
        for(int i=0;i<plan.Count(page);i++){
            var step=plan.At(page,i);
            int number=page*Muster.PerPage+i+1;
            int y=202+i*60;
            var line=Block(panel,"instruction",i%2==0?Iron:new Color(.092f,.099f,.111f),709,y,695,57);
            bool last=number==plan.Order.Length;
            if(last)Block(line,"destination",Gold,0,0,3,57);
            Label(line,number.ToString("00"),8,5,36,46,17,Gold,TextAlignmentOptions.Center,true);
            Label(line,step.Verb.ToUpperInvariant(),48,3,106,27,15,Gold,TextAlignmentOptions.MidlineLeft,true);
            bool cost=step.Price.Length>0;
            Label(line,step.Name,158,2,cost?357:523,28,18,last?Gold:Warm,TextAlignmentOptions.MidlineLeft,true);
            if(cost)Label(line,step.Price,519,3,165,27,16,Warm,TextAlignmentOptions.MidlineRight);
            Label(line,step.Context,48,31,634,24,16,Warm);
        }
        if(page>0)Button(panel,"BACK",709,579,120,40,Iron,()=>{routePage=page-1;Open();},16);
        if(page+1<plan.Pages)Button(panel,"CONTINUE",1267,579,137,40,Accent,()=>{routePage=page+1;Open();},16);
        Label(panel,plan.Pages>1?$"Page {page+1} of {plan.Pages}   •   One route from your starting base":"One route from your starting base",
              835,578,424,41,16,Faint,TextAlignmentOptions.Center);
    }
}
