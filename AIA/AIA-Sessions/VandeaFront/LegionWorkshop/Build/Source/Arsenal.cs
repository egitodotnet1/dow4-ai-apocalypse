// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using HarmonyLib;
using KingArt.BattleLib.Public.Stats;
using UnityEngine;
using Battle=KingArt.BattleLib.Battle;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Unit=KingArt.BattleLib.Entities.Unit;
using Which=KingArt.BattleLib.Combat.UnitAttachmentTargeting;
using StructureSystem=Assets.Code.Gameplay.Structures.StructureSystem;
using SquadList=Il2CppSystem.Collections.Generic.List<int>;
using Upgrades=Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Upgrades.UpgradeOptionId>;
namespace Demeisen.Chaos;

internal static class Arsenal {
    internal static bool Sighted(Carrier c)=>members.TryGetValue(c.Member,out var live)&&ReferenceEquals(c,live);
    static readonly Dictionary<int,List<Carrier>> squads=new();
    static readonly Dictionary<int,Carrier> members=new();
    static readonly Dictionary<int,WeaponOwners> equipment=new();
    static readonly Dictionary<int,FollowerOwners> recruits=new();
    static readonly Dictionary<int,MeleeOwners> melee=new();
    static Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Combat.WeaponModelId> blades;
    static readonly HashSet<int> none=new();
    static readonly Dictionary<int,string> audited=new();
    static int samplesLogged;
    // The native list is read only on the simulation thread. In between full
    // scans inspect only the living IDs for squads with a paid member slot.
    static readonly Dictionary<int,int[]> paidLife=new();
    static SquadList probeLife;
    static readonly Dictionary<int,Loadout> structures=new();
    static readonly Dictionary<int,string> selections=new();
    static readonly HashSet<string> reports=new();
    static IntPtr current;
    static int tick=-1,round;
    static float next,siteDue;
    static bool dirty;
    internal static bool Engaged=>squads.Count!=0||structures.Count!=0;
    internal static int Generation=>round;
    internal static bool Ready=>Wargear.Stock!=null&&current!=IntPtr.Zero;
    public static void Add(Carrier c){
        if(!squads.TryGetValue(c.Owner,out var list))squads[c.Owner]=list=new();
        list.Add(c);dirty=true;
    }
    public static void Remove(Carrier c){
        if(squads.TryGetValue(c.Owner,out var list)){
            list.Remove(c);if(list.Count==0)squads.Remove(c.Owner);
        }
        foreach(int key in members.Where(x=>x.Value==c).Select(x=>x.Key).ToList())members.Remove(key);
        selections.Remove(c.Serial);dirty=true;
    }
    internal static bool Seen(int id,out Vector3 position){
        if(squads.TryGetValue(id,out var list)){
            foreach(var c in list)if(c.Visible&&c.Skin.isVisible){position=c.Origin;return true;}
        }
        position=default;return false;
    }
    internal static bool HasOwner(int id)=>members.ContainsKey(id)||squads.ContainsKey(id)||structures.ContainsKey(id);
    internal static Carrier Find(int owner,Transform at) {
        if(members.TryGetValue(owner,out var individual)&&individual.Alive)return individual;
        if(!squads.TryGetValue(owner,out var list))return null;
        Carrier nearest=null;float squared=float.MaxValue;
        foreach(var c in list){
            if(c.Active==null||!c.Alive||!members.TryGetValue(c.Member,out var mapped)||mapped!=c)continue;
            if(list.Count==1)return c;
            if(!at)continue;
            var dist=(c.Origin-at.position).sqrMagnitude;
            if(dist<squared){nearest=c;squared=dist;}
        }
        return nearest;
    }
    internal static Carrier Swing(int source,int weapon){
        if(members.TryGetValue(source,out var direct)){
            if(!direct.Alive||direct.Member!=source||weapon<0)return null;
            if(melee.TryGetValue(direct.Owner,out var roster)&&!roster.Accepts(weapon,source))return null;
            return direct;
        }
        if(!melee.TryGetValue(source,out var owners))return null;
        int member=owners.Find(weapon);
        return member>=0&&members.TryGetValue(member,out var c)&&c.Owner==source&&c.Member==member&&c.Alive?c:null;
    }
    internal static WalkerMount Mounted(Carrier c,int id,bool touch){
        if(c==null||!c.Visible||!c.Alive||!melee.TryGetValue(c.Owner,out var roster)||
           !members.TryGetValue(c.Member,out var live)||live!=c)return null;
        return roster.Mounts?.Select(id,c.Member,c.Unit,touch);
    }
    static MeleeOwners CollectBlades(Battle battle,int squad,int[] life,string code){
        var cs=battle._combatSystem;
        if(cs==null)return null;
        blades??=new();blades.Clear();
        cs.FillWeaponModelIds(squad,KingArt.BattleLib.Combat.WeaponIterationMode.IncludeMembers,
            KingArt.BattleLib.Combat.CombatInteractionType.Any,blades,false);
        var result=new MeleeOwners(life);
        if(WalkerKit.Known(code))result.Mounts=new MountedNames(code,life);
        for(int j=0;j<blades.Count;j++){
            var key=blades[j];
            if(!cs.TryGetWeaponIdentifier(key,out string registered))continue;
            var item=cs.GetWeapon(key);
            result.Add((int)key,item.OwningEntityId);
            result.Mounts?.Observe((int)key,item.OwningEntityId,registered);
        }
        return result;
    }
    internal static Loadout Site(int owner)=>structures.TryGetValue(owner,out var p)?p:null;

    // Only the simulation callback reads live member, upgrade and building lists.
    // Only Unity Update touches a renderer. Neither waits on the other thread.
    sealed record Request(IntPtr Battle,int Generation,int[] Owners,bool Sites,Dictionary<int,int[]> Probe=null);
    sealed record Squad(string Code,int Slot,Vector3 Center,int Count,Dictionary<int,Vector3> Positions,Dictionary<int,string> Models,
        int[] Life,HashSet<string> Purchased,int Pistol,string Lord,MeleeOwners Blades,RecruitRead Links,bool InstalledKnown);
    sealed class Roster {
        internal readonly Request Scope;
        internal readonly Dictionary<int,Squad> Units=new();
        internal readonly Dictionary<int,Loadout> Sites=new();
        internal readonly Dictionary<int,Protection> Fortified=new();
        internal readonly List<(int,int,string,Vector3)> Seen=new();
        internal readonly List<int> Scanned=new();
        internal readonly Dictionary<int,string> Opening=new();
        internal readonly List<(string,Exception)> Errors=new();
        internal Roster(Request scope){Scope=scope;}
    }
    static Request pending;
    static Roster completed;
    static int outstanding=-1;
    internal static void Attach(Harmony h){
        h.Patch(AccessTools.Method(typeof(StatsSystem),"Update"),postfix:new HarmonyMethod(typeof(Arsenal),nameof(Sample)));
    }
    static void Sample(StatsSystem __instance){
        if(Volatile.Read(ref pending)==null)return;
        var b=Battle.Instance;
        if(b==null||b._statsSystem==null||b._statsSystem.Pointer!=__instance.Pointer)return;
        var request=Interlocked.Exchange(ref pending,null);if(request==null)return;
        var snap=new Roster(request);
        try{
            if(!b._isMultiplayerGame&&b.Pointer==request.Battle&&b._unitSystem!=null&&b._battleParticipantSystem!=null){
                var stock=Wargear.Stock;
                if(request.Sites){
                    try{Firepower.Refresh(b);}catch(Exception e){snap.Errors.Add(("weapon stats",e));}
                }
                Poll(b,stock,snap);
                if(request.Sites)LoadSites(b,stock,snap);
            }
        }catch(Exception e){snap.Errors.Add(("equipment scan",e));}
        Volatile.Write(ref completed,snap);
    }
    // Vectrics battleground north is Unity -Z. Match the game's conversion
    // without invoking renderer methods from the simulation callback.
    static Vector3 World(Vectrics.Vector2D p)=>new Vector3(p.X,0,-p.Y);
    static void Poll(Battle b,Quartermaster stock,Roster snap){
        var us=b._unitSystem;
        foreach(int id in snap.Scope.Owners){
            if(id<0)continue;
            try{
                if(!us.TryGetUnit(id,out Unit unit)||unit==null||unit.MemberCount<1)continue;
                if(snap.Scope.Probe!=null&&snap.Scope.Probe.TryGetValue(id,out var expected)){
                    probeLife??=new SquadList();
                    probeLife.Clear();
                    us.GetAliveMemberEntityIds(id,probeLife,Which.Both);
                    bool same=expected.Length==probeLife.Count;
                    for(int k=0;same&&k<expected.Length;k++)same=expected[k]==probeLife[k];
                    if(same)continue;
                }
                string code=unit.Identifier;
                if(code==null||!stock.Plans.TryGetValue(code,out var plan)||plan.body=="site")continue;
                var slot=unit.BattleSlotId;
                if((int)b._battleParticipantSystem.GetFaction(slot)!=6)continue;
                // Bind by the alive member ID captured during the skin lease. A late-created
                // lease can be matched once against unused live positions in the same squad.
                var models=stock.Retinues.Contains(code)?new Dictionary<int,string>():null;
                var locations=new Dictionary<int,Vector3>();
                for(int mi=0;mi<unit.MemberCount;mi++){
                    if(!us.TryGetMemberInfo(id,mi,out int m,out KingArt.BattleLib.Entities.EntityType _,out string model))continue;
                    if(models!=null&&!string.IsNullOrEmpty(model)){
                        if(models.TryGetValue(m,out var prior)&&prior!=model)models[m]="";
                        else models[m]=model;
                    }
                    if(us.TryGetMemberPosition(id,mi,out Vectrics.Vector2D where))locations[m]=World(where);
                }
                var ids=new SquadList();
                us.GetAliveMemberEntityIds(id,ids,Which.Both);
                var life=new int[ids.Count];
                for(int j=0;j<life.Length;j++)life[j]=ids[j];
                var have=new HashSet<string>();
                var up=b._upgradeSystem;
                RecruitRead links=null;
                bool known=!stock.Buyers.Contains(code);
                if(!known&&up!=null){
                    try{
                        var options=new Upgrades();up.FillInstalledUpgrades(id,options);
                        for(int j=0;j<options.Count;j++){
                            string label=up.GetUpgradeOption(slot,options[j])?.Identifier;
                            if(string.IsNullOrEmpty(label)||!have.Add(label))break;
                        }
                        known=have.Count==options.Count;
                        if(known&&models!=null)links=RecruitCapture.Read(up,slot,id,life,stock,code);
                    }catch(Exception e){snap.Errors.Add(("upgrade snapshot "+id,e));}
                    if(!known)have.Clear();
                }
                int pistol=0,priority=0;string lord="";
                foreach(var topic in stock.Topics){
                    if(Array.IndexOf(topic.units,code)<0||b._researchSystem==null||!b._researchSystem.IsResearched(slot,topic.topic))continue;
                    if(topic.rule=="pistol")pistol=topic.leaders.Count(have.Contains);
                    else Quartermaster.Consider(topic,code,ref lord,ref priority);
                }
                var at=unit.Position;
                MeleeOwners ownership=null;
                if(WalkerKit.Known(code)||code=="unit_dae_plague_bearers"&&have.Count!=0){
                    try{ownership=CollectBlades(b,id,life,code);}catch(Exception e){snap.Errors.Add(("weapon ownership "+code,e));}
                }
                snap.Units[id]=new Squad(code,(int)slot,World(at),unit.MemberCount,locations,models,life,have,pistol,lord,ownership,links,known);
            }catch(Exception e){snap.Errors.Add(("squad scan "+id,e));}
        }
    }
    internal static void Tick(){
        var stock=Wargear.Stock;if(stock==null)return;
        var now=Time.unscaledTime;
        var snap=Interlocked.Exchange(ref completed,null);
        if(snap==null&&!dirty&&now<next&&(paidLife.Count==0||outstanding==round))return;
        var b=Battle.Instance;
        IntPtr ptr=b==null||b._isMultiplayerGame?IntPtr.Zero:b.Pointer;
        if(ptr!=current||ptr!=IntPtr.Zero&&b.CurrentTick<tick){
            members.Clear();selections.Clear();structures.Clear();reports.Clear();Fortress.Reset();Firepower.Reset();Aftermath.Reset();
            equipment.Clear();recruits.Clear();melee.Clear();audited.Clear();paidLife.Clear();samplesLogged=0;
            current=ptr;round++;siteDue=next=0;outstanding=-1;
        }
        if(current==IntPtr.Zero){dirty=false;next=now+.18f;return;}
        tick=b.CurrentTick;
        if(snap!=null&&snap.Scope.Generation==round&&snap.Scope.Battle==ptr){
            outstanding=-1;Dress(stock,snap);
        }
        if(outstanding==round)return;
        if(!dirty&&now<next){
            if(paidLife.Count==0)return;
            // Sample consumes a detached map. Its value arrays are never mutated.
            outstanding=round;
            Volatile.Write(ref pending,new Request(ptr,round,paidLife.Keys.ToArray(),false,new(paidLife)));
            return;
        }
        dirty=false;next=now+.18f;
        bool sites=now>=siteDue;
        if(sites)siteDue=now+.8f;
        if(squads.Count==0&&!sites)return;
        outstanding=round;
        Volatile.Write(ref pending,new Request(ptr,round,squads.Keys.ToArray(),sites));
    }
    static void Dress(Quartermaster stock,Roster snap){
        foreach(var (label,error) in snap.Errors)Plugin.Warn(label,error);
        if(snap.Scope.Sites){
            structures.Clear();WarpView.ScanStart();
            Fortress.Publish(snap.Scope.Battle,tick,snap.Fortified);
            foreach(var s in snap.Sites)structures[s.Key]=s.Value;
            foreach(var (index,entity,name,pos) in snap.Seen)WarpView.Seen(index,entity,name,pos);
            foreach(var index in snap.Scanned)WarpView.Scanned(index);
            Aftermath.Seen(snap.Scope.Battle,snap.Opening);
        }
        if(snap.Scope.Probe==null){
            members.Clear();paidLife.Clear();melee.Clear();
        }else if(snap.Units.Count>0){
            foreach(int member in members.Where(e=>snap.Units.ContainsKey(e.Value.Owner)).Select(e=>e.Key).ToList())
                members.Remove(member);
        }
        foreach(var pair in snap.Units){
            int id=pair.Key;
            if(!squads.TryGetValue(id,out var list))continue;
            try{
                var facts=pair.Value;
                if(facts.Blades==null)melee.Remove(id);else melee[id]=facts.Blades;
                var code=facts.Code;
                if(Rites.Avian(code)&&list.Exists(w=>w.Alive&&w.Visible)){
                    try{WarpView.Arrival(facts.Slot,id,code,facts.Center);}catch(Exception e){Plugin.Warn("arrival",e);}
                }
                var locations=facts.Positions;
                var life=facts.Life;var have=facts.Purchased;var pistol=facts.Pistol;var lord=facts.Lord;
                if(!equipment.TryGetValue(id,out var seats)||seats.Code!=code||seats.Slot!=facts.Slot){
                    equipment[id]=seats=new WeaponOwners(code,facts.Slot);
                    recruits.Remove(id);audited.Remove(id);
                }
                bool pistols=pistol>0&&stock.Looks.ContainsKey(stock.Plans[code].body+".plasma_pistol");
                FollowerOwners additions=null;
                if(facts.Models!=null){
                    if(!recruits.TryGetValue(id,out additions))recruits[id]=additions=new FollowerOwners();
                    additions.Update(stock,code,life,facts.Models,have,pistols,facts.Links);
                }
                int[] places=have.Where(k=>stock.Markers.TryGetValue(k,out var p)&&p.unit==code)
                    .Select(k=>stock.Markers[k].place).Distinct().OrderBy(k=>k).ToArray();
                if((places.Length>0||additions?.Any==true)&&stock.Plans[code].body is not ("brute" or "defiler"))paidLife[id]=life;
                else paidLife.Remove(id);
                bool changed=seats.Update(life,additions?.Eligible??none,pistols,places,facts.InstalledKnown);
                foreach(var c in list)if(c.Member>=0&&c.Unit==code&&c.Alive&&seats.Live(c.Member))locations.Remove(c.Member);
                foreach(var c in list){
                    if(c.Member>=0||c.Unit!=code||!c.Alive)continue;
                    if(life.Length==1&&list.Count==1){c.Member=life[0];continue;}
                    if(locations.Count==0)continue;
                    int pick=-1;float metric=float.MaxValue;
                    var pos=c.Origin;pos.y=0;
                    foreach(var left in locations){
                        if(!seats.Live(left.Key))continue;
                        float delta=(left.Value-pos).sqrMagnitude;
                        if(delta<metric){pick=left.Key;metric=delta;}
                    }
                    if(pick>=0&&(metric<16f||facts.Count==1)){c.Member=pick;locations.Remove(pick);}
                }
                foreach(var c in list)if(c.Unit==code&&c.Alive){
                    // Positional repairs can still show a stock body. They are
                    // never evidence that this renderer belongs to a paid recruit.
                    if(additions?.For(c.Member)!=null&&c.NativeMember!=c.Member)continue;
                    seats.Offer(c.Member,c.Serial,c.Visible);
                }
                if(samplesLogged<360&&(changed||places.Length>0||additions?.Any==true||audited.ContainsKey(id))){
                    var receipt=seats.Models();
                    if(additions?.Any==true)receipt+=" added="+additions.Receipt()+" pistol="+string.Join(",",additions.Eligible.OrderBy(x=>x));
                    if(!audited.TryGetValue(id,out string prior)||prior!=receipt){
                        audited[id]=receipt;samplesLogged++;
                        Plugin.Logbook.LogInfo($"Chaos | paid owners tick={tick} squad={id} {code} life={string.Join(",",life)} bindings={receipt}");
                    }
                }
                for(int j=0;j<list.Count;j++){
                    var c=list[j];if(c.Unit!=code||!c.Alive)continue;
                    bool owner=seats.Matches(c.Member,c.Serial);
                    c.Present(owner);
                    if(!owner){
                        if(c.Active?.Recruit!=null){
                            selections.Remove(c.Serial);
                            c.Equip(stock.ForMember(code,c.Body,Array.Empty<string>(),-1,false,"",null));
                        }
                        continue;
                    }
                    members[c.Member]=c;
                    var s=stock.ForMember(code,c.Body,have,seats.Rank(c.Member),pistols,lord,additions?.For(c.Member));
                    var label=s.Fit.kit+"|"+s.Authority+(s.Recruit==null?"":"|"+s.Recruit.marker);
                    if(selections.TryGetValue(c.Serial,out var old)&&label==old&&c.Wearing(s))continue;
                    selections.Remove(c.Serial);
                    c.Equip(s);
                    if(!c.Wearing(s)){members.Remove(c.Member);continue;}
                    selections[c.Serial]=label;
                    if(reports.Add(label))Plugin.Logbook.LogInfo($"Chaos | fitted {tick} {code} squad {id} member {c.Member} {label} ports {s.Fit.muzzles.Length}");
                }
            }catch(Exception e){Plugin.Warn("squad equipment "+id,e);}
        }
    }
    static void LoadSites(Battle b,Quartermaster stock,Roster snap){
        var ss=b._structureSystem?.TryCast<StructureSystem>();if(ss==null)return;
        for(int i=0;i<9;i++){
            var slot=(Slot)i;
            if(!b._battleParticipantSystem.IsBattleSlotIdValid(slot)||(int)b._battleParticipantSystem.GetFaction(slot)!=6)continue;
            try{
                var list=new SquadList();ss.GetBattleSlotStructuresEntityIds(slot,list);
                Dictionary<string,Protection> guarded=null;
                try{guarded=Fortress.Read(b,slot);}catch(Exception e){snap.Errors.Add(("fortification research",e));}
                for(int z=0;z<list.Count;z++){
                    if(!ss._entityIdToStructureId.TryGetValue(list[z],out var handle))continue;
                    string name=ss.GetIdentifier(handle);
                    if((name is "bdg_dae_hq_s1" or "bdg_cha_temple_s1")&&ss.IsConstructionFinished(handle)){
                        // If both first appear in one scan, their enumeration
                        // order does not establish which branch was selected.
                        if(snap.Opening.TryGetValue(i,out var first)&&first!=name)snap.Opening[i]="";
                        else snap.Opening.TryAdd(i,name);
                    }
                    if(name!=null&&guarded!=null&&guarded.TryGetValue(name,out var cover)){
                        try{
                            if(ss.GetCurrentPhase(handle).ToString()=="FinishedStructure")snap.Fortified[list[z]]=cover;
                        }catch(Exception e){snap.Errors.Add(("fortification "+name,e));}
                    }
                    if(name!=null&&stock.Plans.TryGetValue(name,out var p)&&p.body=="site"&&p.primary!="")
                        snap.Sites[list[z]]=stock.Select(name,Array.Empty<string>(),0);
                    if(Rites.ForSite(name)||name is "bdg_dae_maledictum_s1" or "bdg_cha_hq_super_s1"){
                        var point=ss.GetStructurePosition(handle);
                        snap.Seen.Add((i,list[z],name,World(point)));
                    }
                }
                snap.Scanned.Add(i);
            }catch(Exception e){snap.Errors.Add(("turret equipment",e));}
        }
    }
}
