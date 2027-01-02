// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
namespace Demeisen.Chaos;

// Records are built from the supplied EBPS hardpoint, the matching wargear marker
// and the extracted visual effect GUID. Owner names are exact and case-sensitive.
internal sealed record Round(string family,string delivery,string template,string weapon_id,string stock_type,
    string template_guid,string shot,string flash,string impact,string warmup,string shot_guid,
    string flash_guid,string impact_guid,string warmup_guid,string variant,string tint,float diameter,float speed) {
    public bool Beam=>delivery=="beam";
    internal bool Moving=>delivery is "round" or "plasma" or "orb" or "rocket" or "lob" or "drop" or "shell" or "wave";
    public bool Kinetic=>delivery=="round"||delivery=="plasma"||delivery=="shell";
    public bool UsesProjectileSet=>template!=""&&stock_type=="VisualWeaponProjectile";
}
internal sealed record WeaponPart(string file,int joint,float[] at,float[] q,float[] size);
internal sealed record Nozzle(int joint,float[] at,float[] direction,string family);
internal sealed record Equipment(string kit,string body,string choice,string cut,string motion,bool folding,int joints,WeaponPart[] parts,Nozzle[] muzzles,string skin,Carry carry=null,float[][] edge=null);
internal sealed record Armament(string unit,string body,string host,string choice,string primary,Dictionary<string,string> match,string basis) {
    public string FromStock(string name){
        if(!string.IsNullOrEmpty(name))foreach(var p in match)
            foreach(string text in p.Key.Split('|'))
                if(name.IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0)return p.Value;
        return primary;
    }
}
internal sealed record Purchase(string marker,string unit,int place,int mount,string kit,string family,string weapon,string simulation,string stock);
internal sealed record ArmResearch(string topic,string rule,string[] units,string[] leaders,string choice="",string family="",int priority=0,string[] keys=null);
internal sealed record Follower(string marker,string unit,int place,string row,string role,string donor,string variant,string weapon,string family,string surface);
internal sealed record WeaponsFile(int version,Dictionary<string,string> assets,Round[] profiles,Equipment[] kits,Armament[] actors,Purchase[] purchases,ArmResearch[] research,Follower[] followers=null);
internal sealed record Loadout(Armament Plan,Equipment Fit,string Changed,string Authority,bool Missile,bool Twin,bool Desecration,bool Touch,Follower Recruit=null) {
    public string Select(string host){
        if(!string.IsNullOrEmpty(Changed))return Changed;
        string kind=Plan.FromStock(host);
        if(Plan.body=="defiler"){
            if(Twin&&kind=="Autocannon")return "Lascannon";
            if(Missile&&kind=="HeavyFlame")return "Missile";
            if(Desecration&&kind=="Battle")return "Desecration";
        }
        return kind;
    }
    public int Feed(string family,int barrel,string host){
        if(Fit?.kit=="brute.base"&&family=="HeavyFlame"&&Fit.muzzles.Length==2)
            return string.Equals(host,"weapon_flamethrower_heavyflamer",StringComparison.OrdinalIgnoreCase)?1:0;
        return barrel;
    }
    public int NozzleFor(string family,int barrel){
        if(Fit==null)return -1;
        var z=Fit.muzzles;
        int count=0;
        bool IsMatch(Nozzle d)=>d.family==family||d.family=="*"||
            family=="PlasmaPistol"&&d.family=="Pistol";
        foreach(var p in z)if(IsMatch(p))count++;
        if(count<1)return -1;
        int n=(barrel&int.MaxValue)%count;
        for(int i=0;i<z.Length;i++)if(IsMatch(z[i])&&n--==0)return i;
        return -1;
    }
}
internal sealed class Quartermaster {
    public readonly Dictionary<string,Round> Rounds;
    public readonly Dictionary<string,Armament> Plans;
    public readonly Dictionary<string,Equipment> Looks;
    public readonly Dictionary<string,Purchase> Markers;
    public readonly ArmResearch[] Topics;
    public readonly Dictionary<string,Follower> Followers;
    public readonly HashSet<string> Buyers=new(StringComparer.Ordinal),Pistols=new(StringComparer.Ordinal);
    public readonly HashSet<string> Retinues=new(StringComparer.Ordinal);
    readonly Dictionary<string,Round> colors=new(StringComparer.Ordinal);
    readonly Dictionary<string,ArmResearch> commander=new(StringComparer.Ordinal);
    public readonly string Dir;
    readonly Dictionary<string,string> files;
    static void Require(bool ok,string e){if(!ok)throw new InvalidDataException(e);}
    public string FileFor(string name){
        if(string.IsNullOrEmpty(name)||!files.ContainsKey(name)||name.Contains("..")||name.Contains('\\')||name.Contains(':')||Path.IsPathRooted(name))throw new InvalidDataException("unexpected weapon path");
        return Path.Combine(Dir,name);
    }
    public Quartermaster(string path,Dictionary<string,Recipe> roster=null,string expected=null){
        Dir=path;var file=Path.Combine(path,"Armory.json");
        if(expected!=null)Require(string.Equals(Recipe.Digest(file),expected,StringComparison.OrdinalIgnoreCase),"equipment manifest differs");
        var d=JsonSerializer.Deserialize<WeaponsFile>(File.ReadAllBytes(file));
        Require(d!=null&&d.version==3&&d.assets.Count>0&&d.assets.Count<2048,"equipment version");
        files=d.assets;
        foreach(var f in files)Require(string.Equals(Recipe.Digest(FileFor(f.Key)),f.Value,StringComparison.OrdinalIgnoreCase),"kit changed "+f.Key);
        Rounds=d.profiles.ToDictionary(r=>r.family);
        Plans=d.actors.ToDictionary(r=>r.unit);
        Looks=d.kits.ToDictionary(r=>r.kit);
        Markers=d.purchases.ToDictionary(r=>r.marker);Topics=d.research;
        Followers=(d.followers??Array.Empty<Follower>()).ToDictionary(f=>f.marker);
        Buyers.UnionWith(d.purchases.Select(p=>p.unit));
        Retinues.UnionWith(Followers.Values.Select(f=>f.unit));
        Buyers.UnionWith(Retinues);
        foreach(var change in Topics.Where(t=>t.rule=="pistol"))Pistols.UnionWith(change.leaders);
        if(Followers.Count>0)CheckFollowers();
        foreach(var r in d.profiles){
            Require(r.diameter>0&&r.diameter<=3&&r.speed>=0&&r.speed<=2000&&r.tint.Length==6,r.family);
            foreach(var s in new[]{r.template_guid,r.shot_guid,r.flash_guid,r.impact_guid,r.warmup_guid})
                Require(s==""||Guid.TryParseExact(s,"N",out _),"effect reference");
        }
        foreach(var k in d.kits){
            Require(k.kit==k.body+"."+k.choice&&k.joints>0&&k.joints<=512&&k.muzzles.Length<=64&&k.parts.Length<=16,k.kit);
            if(k.motion!="")FileFor(k.motion);
            if(k.carry!=null)Require(k.carry.Fits(k),"invalid arm fit "+k.kit);
            if(k.edge!=null)Require(k.body=="angron"&&k.carry?.socket==51&&k.carry.elbow==34&&k.motion!=""&&k.cut!=""&&
                k.parts.Length==1&&k.parts[0].joint==51&&k.muzzles.Length==1&&k.muzzles[0].joint==90&&k.edge.Length is 6 or 7&&k.edge.All(Vector),"invalid sword "+k.kit);
            if(k.cut!="")FileFor(k.cut);
            foreach(var p in k.parts){
                FileFor(p.file);
                Require((uint)p.joint<(uint)k.joints&&Vector(p.at)&&Vector(p.size)&&p.q.Length==4&&
                    Math.Abs(p.q.Sum(x=>x*x)-1)<.001f&&p.size.All(x=>x>.001f&&x<8),"weapon part");
            }
            foreach(var m in k.muzzles)Require((uint)m.joint<(uint)k.joints&&Vector(m.at)&&Vector(m.direction)&&
                Math.Abs(m.direction.Sum(x=>x*x)-1)<.001f&&(m.family=="*"||Rounds.ContainsKey(m.family)),"weapon nozzle");
        }
        foreach(var p in Plans.Values){
            Require(p.primary==""||Rounds.ContainsKey(p.primary),"primary presentation");
            Require(p.match.Values.All(k=>Rounds.ContainsKey(k)),p.unit);
            if(p.body=="site"){Require(p.unit.StartsWith("bdg_cha_")||p.unit.StartsWith("bdg_dae_"),p.unit);continue;}
            var a=Looks[p.body+"."+p.choice];
            if(roster!=null){
                Require(roster.TryGetValue(p.unit,out var b)&&b.Key==p.body&&string.Equals(b.MeshDigest,a.skin,StringComparison.OrdinalIgnoreCase),p.unit);
                foreach(var l in Looks.Values.Where(l=>l.body==a.body))Require(l.skin==a.skin&&l.joints==b.Bones+(l.folding?5:0),"body and weapons use different joints");
            }
        }
        foreach(var change in Topics){
            Require(change.units.Length>0&&change.units.All(Plans.ContainsKey)&&change.leaders!=null,change.topic);
            if(change.rule=="pistol")continue;
            if(change.rule=="blade"){
                Require(change.units.Length==1&&change.units[0]=="unit_dae_primarch_angron"&&change.priority==1&&
                    change.topic=="res_cha_angron_"+change.choice&&change.keys?.Length==1&&change.keys[0].EndsWith("_angron",StringComparison.Ordinal)&&
                    string.IsNullOrEmpty(change.family)&&Looks["angron."+change.choice].edge!=null,"blade "+change.topic);
                commander.Add(change.topic,change);continue;
            }
            Require(change.rule=="commander"&&change.keys!=null&&change.keys.Length==change.units.Length&&change.priority>0&&
                change.keys.All(key=>!string.IsNullOrEmpty(key))&&Rounds.ContainsKey(change.family),change.topic);
            foreach(string name in change.units){
                var host=Plans[name];
                Require((host.body is "lord" or "scarab" or "cr_chaoslord" or "cr_lordkhorne" or "cr_lordnurgle" or "cr_lordslaanesh") && name.StartsWith("unit_cha_lord",StringComparison.Ordinal)&&
                    Looks.TryGetValue(host.body+"."+change.choice,out var fit)&&fit.muzzles.Length>0,change.topic);
            }
            commander.Add(change.topic,change);
        }
        foreach(var p in d.purchases){
            var a=Plans[p.unit];
            Require(p.place>0&&p.place<=32&&Rounds.ContainsKey(p.family)&&
                (p.kit=="ammo"||p.kit=="touch"||p.kit=="desecration"||Looks.ContainsKey(a.body+"."+p.kit)),p.marker);
        }
    }
    void CheckFollowers(){
        Require(Followers.Count==79&&Followers.Values.Count(f=>f.role=="horror")==48&&
            Pistols.Count==12&&Pistols.All(m=>Followers.TryGetValue(m,out var f)&&f.role=="leader"),"additional member coverage");
        foreach(var f in Followers.Values){
            Require(Plans.ContainsKey(f.unit)&&!Markers.ContainsKey(f.marker)&&!string.IsNullOrEmpty(f.row)&&
                !string.IsNullOrEmpty(f.donor)&&f.place>0&&f.place<=12&&
                f.marker.StartsWith("upg_"+f.unit.Substring(5)+"_l"+f.place+"_",StringComparison.Ordinal),f.marker);
            if(f.role!="horror"){
                Require(f.role is "icon" or "leader"&&f.family==""&&f.surface==""&&f.weapon==""&&f.variant==""&&f.unit!="unit_dae_horblu",f.marker);
                continue;
            }
            Require(f.unit=="unit_dae_horblu"&&Plans[f.unit].body=="shadow"&&Looks["blue.base"].joints==39&&
                f.row=="spm_intercessorsgt_boltrifle"&&f.marker.EndsWith("_"+f.variant,StringComparison.Ordinal)&&
                f.donor=="daemon_horblu_"+f.variant&&f.surface=="Followers/"+f.variant+"/donor.mkmesh"&&
                (f.variant,f.weapon,f.family) is ("purple","daemons_doombolt","Doom") or ("green","daemons_poison_bolt","Poison")
                    or ("red","daemons_firebolt","Firebolt") or ("yellow","daemons_firebolt_artillery","Firebolt"),f.marker);
            FileFor(f.surface);
            var basic=Rounds[f.family];
            // Keep flight time tied to the host. The two Firebolts use different
            // colours and diameters, including the larger artillery head.
            colors.TryAdd(f.variant,f.variant switch{
                "yellow"=>basic with{variant="firebolt artillery",tint="ffdf36",diameter=.427f},
                "red"=>basic with{tint="ff421e"},
                _=>basic
            });
        }
        Require(colors.Count==4,"Horror colors");
    }
    readonly Dictionary<string,Round> oracles=new();
    internal Round Display(Loadout view,Round shot){
        if(view.Plan.unit==TraitorEngines.Oracle){
            if(oracles.TryGetValue(shot.family,out var result))return result;
            string tint=shot.family switch {"Change"=>"13cff5","Claws"=>"57fa7a","Firebolt"=>"bd3dff","WarpFlame"=>"ff1563",_=>shot.tint};
            var variant=shot with {tint=tint};
            oracles.Add(shot.family,variant);
            return variant;
        }
        var f=view.Recruit;
        return f!=null&&f.role=="horror"&&f.family==shot.family&&colors.TryGetValue(f.variant,out var r)?r:shot;
    }
    // A rig match is required as well as the installed option. During a delayed
    // avatar change retain the native shot, never colour a horned squadmate.
    internal Loadout ForMember(string unit,string body,IEnumerable<string> installed,int rank,bool researched,string lord,Follower f){
        if(f!=null&&(f.unit!=unit||!Followers.TryGetValue(f.marker,out var known)||f!=known||!installed.Contains(f.marker)))f=null;
        if(unit=="unit_dae_horblu"&&body=="blue"){
            if(f?.role!="horror")f=null;
            return new Loadout(Plans[unit],Looks["blue.base"],f?.family??"",f?.marker??"base",false,false,false,false,f);
        }
        if(f?.role=="horror")f=null;
        var gear=Select(unit,installed,rank,researched&&f!=null&&Pistols.Contains(f.marker),lord);
        return f==null?gear:gear with{Recruit=f};
    }
    static bool Vector(float[] a)=>a.Length==3&&a.All(x=>x>-256&&x<256);
    // Highest completed step wins. Contradictory choices at the same
    // tier leave the base gun in place. Never infer a mark from the body.
    internal static void Consider(ArmResearch route,string code,ref string selection,ref int priority){
        if((route.rule!="commander"&&route.rule!="blade")||Array.IndexOf(route.units,code)<0)return;
        if(route.priority>priority){selection=route.topic;priority=route.priority;}
        else if(route.priority==priority&&route.topic!=selection)selection="";
    }
    // Rank is the currently living carrier within its squad, in stable entity order.
    // Surplus purchases stay installed and reappear when the squad reinforces.
    public Loadout Select(string unit,IEnumerable<string> installed,int rank,bool plasmaLeader=false,string lordGun=""){
        var actor=Plans[unit];string choice=actor.choice,changed="",entry="base";
        bool missile=false,twin=false,desecration=false,touch=false;
        var options=new SortedDictionary<int,Purchase>();
        foreach(var code in installed){
            if(!Markers.TryGetValue(code,out var a)||a.unit!=unit)continue;
            if(options.TryGetValue(a.place,out var v)&&StringComparer.Ordinal.Compare(v.marker,a.marker)<=0)continue;
            options[a.place]=a;
        }
        if(actor.body=="defiler"){
            foreach(var o in options.Values){
                if(o.kit=="missile")missile=true;
                if(o.kit=="twin_las")twin=true;
                if(o.kit=="desecration")desecration=true;
            }
            if(missile||twin)choice=missile&&twin?"pair":missile?"missile":"twin_las";
            if(options.Count>0)entry=string.Join("+",options.Values.Select(v=>v.marker));
        }else if(plasmaLeader&&Looks.ContainsKey(actor.body+".plasma_pistol")){
            choice="plasma_pistol";entry="res_cha_plasma_pistol_research";changed="PlasmaPistol";
        }else if(!string.IsNullOrEmpty(lordGun)&&commander.TryGetValue(lordGun,out var route)&&Array.IndexOf(route.units,unit)>=0){
            choice=route.choice;entry=route.topic;changed=route.rule=="blade"?"":route.family;
        }else if(rank>=0&&rank<options.Count){
            var p=options.Values.ElementAt(rank);
            entry=p.marker;
            if(p.kit=="touch")touch=true;
            else{
                changed=p.family;
                if(p.kit!="ammo")choice=p.kit;
            }
        }
        var fit=actor.body=="site"?null:Looks[actor.body+"."+choice];
        return new Loadout(actor,fit,changed,entry,missile,twin,desecration,touch);
    }
}
