// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
namespace Demeisen.Chaos;

internal sealed class RankBook {
    internal const string Config="b162ac917887b34320fe945218abb9948facdf99d8df6867660576cf306fbd8d";
    internal const int Last=42;
    internal const string FactionName="Chaos Undivided";
    internal const int LastOrdinary=22,TitanLevel=26,QualifiedRecruits=113;
    internal const string Titan="dies_irae",AllTraining="all_recruits";
    internal sealed record Level(int Number,int NativeLabel,int XP,string Summary,string Portrait,
                                 string[] Rewards,bool Training);
    internal sealed record Need(string Label,string Text);
    internal sealed record Card(string Title,string Price,string Kind,Need[] Match);
    readonly Dictionary<string,int> levels=new(StringComparer.Ordinal);
    readonly Dictionary<string,Card> cards=new(StringComparer.Ordinal);
    readonly Dictionary<string,string> studies=new(StringComparer.Ordinal);
    readonly Dictionary<string,int> acceleration=new(StringComparer.Ordinal);
    readonly Level[] rows=new Level[Last];
    RankBook(){}
    static string Safe(JsonElement e,string prop,int limit=180){
        string text=e.GetProperty(prop).GetString();
        if(text==null||text.Length>limit||text.Contains('<')||text.Contains('>')||text.Any(char.IsControl))
            throw new InvalidDataException("invalid progression text "+prop);
        return text;
    }
    static bool Id(string key,string prefix)=>key.Length<96&&key.StartsWith(prefix,StringComparison.Ordinal)&&
        key.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');
    static string[] List(JsonElement row,string key)=>row.GetProperty(key).EnumerateArray().Select(x=>x.GetString()).ToArray();
    internal static RankBook Read(JsonElement data){
        if(data.GetProperty("schema").GetInt32()!=2||data.GetProperty("key").GetString()!=Config||
           data.GetProperty("faction").GetInt32()!=6||data.GetProperty("name").GetString()!=FactionName||
           data.GetProperty("xpKey").GetString()!="faction_6")
            throw new InvalidDataException("faction level source changed");
        var book=new RankBook();
        foreach(var item in data.GetProperty("minRank").EnumerateObject()){
            var n=item.Value.GetInt32();
            if(n<1||n>LastOrdinary||!(Id(item.Name,"unit_cha_")||Id(item.Name,"unit_dae_")||
               TraitorEngines.Enrolled(item.Name,n)))
                throw new InvalidDataException("unit level "+item.Name);
            book.levels.Add(item.Name,n);
        }
        foreach(var item in data.GetProperty("cards").EnumerateObject()){
            var v=item.Value;
            var conditions=v.GetProperty("requirements").EnumerateArray().Select(
                x=>new Need(Safe(x,"label",40),Safe(x,"text"))).ToArray();
            var card=new Card(Safe(v,"title",80),Safe(v,"price",80),Safe(v,"kind",32),conditions);
            if(!book.levels.ContainsKey(item.Name)||conditions.Length is 0 or >8||card.Title.Length==0)
                throw new InvalidDataException(item.Name);
            book.cards.Add(item.Name,card);
        }
        const int actors=197+TraitorEngines.Count;
        if(book.levels.Count!=actors||book.cards.Count!=actors)throw new InvalidDataException("incomplete rewards");
        foreach(var item in data.GetProperty("studyRanks").EnumerateObject()){
            int n=item.Value.GetInt32();
            if(n<1||n>LastOrdinary||!(Id(item.Name,"res_cha_")||Id(item.Name,"res_dae_")))
                throw new InvalidDataException("study "+item.Name);
            book.levels.Add(item.Name,n);
            book.studies.Add(item.Name,Safe(data.GetProperty("studyNames"),item.Name,90));
        }
        if(book.studies.Count!=11)throw new InvalidDataException("dedicated studies");
        foreach(var entry in data.GetProperty("productionRanks").EnumerateObject()){
            int tier=entry.Value.GetInt32();
            if(tier<=LastOrdinary||tier>=Last||tier==TitanLevel||
               !book.cards.TryGetValue(entry.Name,out var card)||card.Kind!="Recruit")
                throw new InvalidDataException("training "+entry.Name);
            book.acceleration.Add(entry.Name,tier);
        }
        if(book.acceleration.Count!=QualifiedRecruits)throw new InvalidDataException("recruit count");
        var titan=data.GetProperty("titan");
        if(titan.GetProperty("actor").GetString()!=Titan||titan.GetProperty("rank").GetInt32()!=TitanLevel||
           titan.GetProperty("bound").GetBoolean())throw new InvalidDataException("unexpected Titan registration");
        book.ReadRows(data.GetProperty("rows"));
        TraitorEngines.Verify(book);
        return book;
    }
    void ReadRows(JsonElement table){
        int ordinal=0,total=0;
        var offers=new HashSet<string>(StringComparer.Ordinal);
        var taught=new HashSet<string>(StringComparer.Ordinal);
        foreach(var v in table.EnumerateArray()){
            int n=++ordinal;
            if(n>Last)throw new InvalidDataException("rank count");
            if(n>1)total+=Math.Min(500,150+n*50);
            int label=v.GetProperty("label").GetInt32();
            if(v.GetProperty("rank").GetInt32()!=n||v.GetProperty("xp").GetInt32()!=total||
               label!=(n==15?12:n))throw new InvalidDataException("XP boundary "+n);
            var unlock=List(v,"unlocks");
            var results=List(v,"results");
            var study=List(v,"studies");
            var train=List(v,"productionUnits");
            int pct=v.GetProperty("productionBonusPct").GetInt32(),all=v.GetProperty("allRecruitBonusPct").GetInt32();
            string portrait=Safe(v,"portrait",96);
            bool ordinary=n<=LastOrdinary,group=!ordinary&&n!=TitanLevel&&n!=Last;
            bool special=n==TitanLevel||n==Last;
            if(ordinary!=(unlock.Length>0)||(!ordinary&&results.Length+study.Length!=0)||group!=(train.Length>0)||
                pct!=(group?10:0)||all!=(n==Last?10:0)||v.GetProperty("pendingTitan").GetString()!=(n==TitanLevel?Titan:null)||
                portrait!=(n==TitanLevel?Titan:PortraitKeys.For(n))||
                (special?portrait!=Titan:!(ordinary?unlock:train).Contains(portrait)))
                throw new InvalidDataException("reward type "+n);
            var list=new List<string>();
            void Add(string[] names,bool result=false,bool research=false){
                foreach(string key in names){
                    if(!offers.Add(key)||!levels.TryGetValue(key,out int level)||level!=n||
                       (research?!studies.ContainsKey(key):!cards.ContainsKey(key)||(cards[key].Kind=="Result")!=result))
                        throw new InvalidDataException("invalid grant "+key);
                    list.Add(key);
                }
            }
            Add(unlock);Add(results,true);Add(study,false,true);
            foreach(string key in train){
                if(!taught.Add(key)||acceleration.GetValueOrDefault(key)!=n)
                    throw new InvalidDataException("training row "+n);
                list.Add(key);
            }
            if(n==TitanLevel)list.Add(Titan);
            if(n==Last)list.Add(AllTraining);
            string title=Safe(v,"title",80);
            if(list.Count==0||title.Length==0)throw new InvalidDataException("empty rank "+n);
            rows[n-1]=new(n,label,total,title,portrait,list.ToArray(),group||n==Last);
        }
        if(ordinal!=Last||offers.Count!=levels.Count||taught.Count!=QualifiedRecruits)
            throw new InvalidDataException("incomplete faction rank schedule");
    }
    internal Card Reward(int rank,string key,bool speedAvailable){
        if(key==Titan)return new("Dies Irae","Rank 26   •   In development","Titan",
            new[]{new Need("Availability","The Titan is reserved for this rank. Recruitment is unavailable in this build.")});
        if(At(rank).Training){
            bool all=rank==Last;
            string title=all?"All regular recruits":Title(key);
            string effect=all?"All 113 regular recruits train 20% faster in total. A 90 second order takes 75 seconds.":
                "Train this unit 10% faster at any of its producers. Recruitment costs and requirements stay the same.";
            return new(title,speedAvailable?(all?"Total training speed +20%":"Training speed +10%"):"Training bonus pending",
                "Training",new[]{new Need(speedAvailable?"Production":"Planned bonus",effect),
                new Need("Applies to","New training orders only. Reinforcements, spells and research keep their usual duration.")});
        }
        if(studies.ContainsKey(key))return new(studies[key],"Research eligibility","Research",
            new[]{new Need("Research","This study becomes available when its usual building and research requirements are met.")});
        return Info(key);
    }
    internal int TrainingRank(string id){
        string key=CardId.Resolve(id,acceleration);
        return key==null?0:acceleration[key];
    }
    internal int Bonus(string id,int rank){
        int needed=TrainingRank(id);
        return rank<needed||rank>Last||needed==0?0:rank==Last?20:10;
    }
    internal Level At(int rank)=>rank>0&&rank<=Last?rows[rank-1]:throw new ArgumentOutOfRangeException(nameof(rank));
    internal Card Info(string id)=>cards[id];
    internal string Canonical(string name)=>CardId.Resolve(name,levels);
    internal int Required(string name){
        string id=Canonical(name);
        return id==null?0:levels[id];
    }
    internal string Title(string id)=>id==Titan?"Dies Irae":id==AllTraining?"All regular recruits":
        cards.TryGetValue(id,out var card)?card.Title:studies[id];
    internal int Rank(int xp){
        if(xp<0)return 0;
        int low=0,high=Last;
        while(low<high){
            int mid=(low+high)>>1;
            if(xp<rows[mid].XP)high=mid;else low=mid+1;
        }
        return low;
    }
    internal bool Locked(string id,int earned)=>earned is >=1 and <=Last&&Required(id)>earned;
}
