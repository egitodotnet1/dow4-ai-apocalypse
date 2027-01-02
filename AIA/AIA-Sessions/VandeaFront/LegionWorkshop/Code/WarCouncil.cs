// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
namespace NorthVandea;

// The normal production system owns prices, population, active offers, queues and the order.
// Rank only the simultaneous offers from this completed producer.
internal static class WarCouncil {
    internal const string Myrmidon="unit_cha_knight_myrmidon", Oracle="unit_cha_titan_oracle";
    internal const string Brass="unit_cha_knight_despoiler", Mire="unit_cha_knight_nurglite";
    internal const string Fulgrim="unit_cha_primarch_fulgrim", Howitzer="unit_cha_siege_howitzer";
    internal const string Banelord="unit_am_titan_banelord";
    internal static bool Veteran(string id)=>id==Banelord;
    internal static bool Machine(string id)=>Veteran(id)||id is Myrmidon or Oracle or Brass or Mire or Fulgrim;
    internal static int RequiredMark(string id)=>id switch { Brass=>1,Mire=>2,Fulgrim=>4,Oracle=>8,_=>0 };
    // The local gold admission and AI must agree. Reject a mixed patron rather than choosing whichever appears first.
    internal static bool Faith(string id,bool blood,bool rot,bool song,bool change){
        int set=(blood?1:0)|(rot?2:0)|(song?4:0)|(change?8:0);
        int needed=RequiredMark(id);
        return Machine(id)&&(needed==0||set==needed);
    }
    // A smaller, immediate commission wins over a distant one. If both can be paid for now,
    // let nearby allies field a different first heavy, then alternate on later commissions.
    internal static int Score(string id,string saved,int seed,int slot,int tries,float req,float power,
        float population,float limit,float cost,float electric,float bodies){
        if(slot<2||slot>4||!Machine(id)||tries<0||!float.IsFinite(req+power+population+limit+cost+electric+bodies)||
           req<0f||power<0f||population<0f||population>limit||cost<=0||electric<=0||bodies<=0||bodies>160||bodies>limit||
           population<bodies&&limit<2*bodies+30||saved!=null&&id!=saved)return -1;
        bool enough=req>=cost&&power>=electric&&population>=bodies;
        bool heavy=((seed^slot^tries)&1)==0;
        int priority=(id==Banelord)==heavy?4:1;
        if(enough)return 100000+priority;
        float shortfall=MathF.Max(cost-req,0)+2*MathF.Max(electric-power,0)+8*MathF.Max(bodies-population,0);
        return 60000-(int)MathF.Min(59000,shortfall*8)+priority;
    }
}
