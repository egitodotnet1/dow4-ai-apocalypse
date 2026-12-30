using System;
using System.Collections.Generic;
using KingArt.BattleLib;
using KingArt.BattleLib.Entities;
using KingArt.BattleLib.Messages.Public;
using KingArt.BattleLib.Upgrades;
using KingArt.BattleLib.Resources;
using KingArt.GameLib;
using Princeps.Field;
using UnityEngine;
using Vectrics;
using Troop=KingArt.BattleLib.Entities.Unit;

namespace Princeps.Ground;

// Consume only the current battle's own damage and fatal-removal notices. Never infer a death from culling.
internal sealed class Recovery
{
    readonly Game game;
    readonly Wardrobe suits;
    readonly Objects owned;
    readonly World world;
    readonly GameObject debris;
    readonly Dictionary<string,Mesh> arms=new();
    readonly Dictionary<string,LostWeapon> shells=new();
    readonly List<Drop> items=new();
    readonly HashSet<(int,int)> taken=new();
    readonly Il2CppSystem.Collections.Generic.List<int> allies=new();
    readonly Dictionary<int,Seen> seen=new();
    readonly List<int> stale=new();
    int tick=-1;
    float refresh;
    bool deathEvents=true,damageEvents=true,memberEvents=true;
    Drop trying;
    float held;
    Charge asking;
    bool quoted;
    const string plasma="unit_am_guardsmen_specialweapons";
    const string upgrade="upg_imp_guardsman_plasmagun";
    int pending=-1;
    float until;
    Drop requested;
    sealed record Seen(int Parent,string Unit,Vector3 Where,float Age);
    sealed class Drop
    {
        internal int Member;
        internal Weapon Kind;
        internal string Type;
        internal LostWeapon.Rest Landing;
        internal float DroppedAt;
        internal bool OnGround;
        internal void Settle(float now)
        {
            if(OnGround)return;
            float age=now-DroppedAt;
            var pose=Landing.Pose(age);
            Part.transform.SetPositionAndRotation(pose.position.U(),pose.rotation.U());
            OnGround=age>=LostWeapon.Rest.Duration;
        }
        internal float Expiry;
        internal GameObject Part;
        internal GameObject Exitus;
    }

    internal Recovery(Objects assets,Wardrobe wardrobe,World area,Game live)
    {
        game=live;world=area;owned=assets;suits=wardrobe;
        debris=owned.Make("salvage",suits.Take("unit_am_assassin").Layer);
    }
    internal void Show(bool show)
    {
        debris.SetActive(show);
        if(!show) { trying=null;held=0;seen.Clear(); }
    }
    void Sample(Vector3 eye)
    {
        var us=Battle.UnitSystem;
        allies.Clear();us.GetBattleSlotUnitsEntityIds(game.LocalPlayerBattleSlotId,allies);
        stale.Clear();
        foreach(var pair in seen) if(Time.time-pair.Value.Age>.82f) stale.Add(pair.Key);
        foreach(int key in stale) seen.Remove(key);
        for(int i=0;i<allies.Count;i++)
        {
            if(!us.TryGetUnit(allies[i],out Troop u) || u==null || u.BattleSlotId!=game.LocalPlayerBattleSlotId ||
               !u.IsActive || !suits.Has(u.Identifier) || Battle.ReserveSystem.IsUnitInReserve(u.EntityId)) continue;
            var pos=Vector2DUtil.ToVector3(u.Position,eye.y);
            if((pos-eye).sqrMagnitude>38*38) continue;
            for(int j=0;j<Math.Min(u.MemberCount,32);j++)
            {
                int member=u.GetMemberEntityId(j);
                if(!us.TryGetMemberPosition(u.EntityId,j,out var loc)) continue;
                var point=Vector2DUtil.ToVector3(loc,0);
                string model=u.Identifier;
                if(model==plasma || model=="unit_imp_guardsman_plasmagun-max")
                {
                    if(!us.TryGetUnitMemberIdentifier(member,out string id) || string.IsNullOrEmpty(id)) continue;
                    model=id.Contains("plasma",StringComparison.OrdinalIgnoreCase)?plasma:"unit_am_guardsmen";
                    if(Record.Inspect && !seen.ContainsKey(member))
                        Record.Event("equipment",$"entity={u.EntityId} member={member} type={id} donor={model}");
                }
                seen[member]=new(u.EntityId,model,point,Time.time);
            }
        }
    }
    // Hold the current interaction and keep specialist weapons available during a squad wipe.
    // Pool the renderers, prefer an expired item, then the oldest ordinary gun away from the player.
    const int pool=24;
    Drop FindSpace(string type,Vector3 eye)
    {
        Drop spare=null;
        float lowest=float.PositiveInfinity;
        foreach(var d in items)
        {
            if(d==requested || d==trying) continue;
            if(!d.Part.activeSelf || d.Expiry<=Time.time) return d;
            if(items.Count<pool || d.Type==plasma && type!=plasma) continue;
            float gap=(d.Part.transform.position-eye).sqrMagnitude;
            if(gap<3*3) continue;
            float score=d.Expiry+(d.Type==plasma?120:0);
            if(score>=lowest) continue;
            spare=d;lowest=score;
        }
        if(spare!=null && Record.Inspect)
            Record.Event("recycle",$"out={spare.Type} oldMember={spare.Member} incoming={type}");
        return spare;
    }
    void Corpse(int parent,int member,Seen sight,Vector3 eye)
    {
        if(sight.Parent!=parent || Time.time-sight.Age>1f || taken.Contains((parent,member))) return;
        if(Record.Inspect) Record.Event("casualty",$"squad={parent} member={member} recorded={sight.Unit}");
        var p=sight.Where;
        if(!world.Ground(p.N(),out var h)) return;
        p.y=h+.13f;
        if((eye-p).sqrMagnitude>38*38) return;
        var v=p-eye;
        if(v.magnitude>.1f && world.Reach(eye.N(),v.normalized.N(),v.magnitude,0)<v.magnitude-.2f) return;
        taken.Add((parent,member));
        var drop=FindSpace(sight.Unit,eye);
        if(drop==null && items.Count>=pool)
        {
            if(Record.Inspect) Record.Event("capacity",$"protected existing drops, skipped member={member}");
            return;
        }
        var kit=suits.Take(sight.Unit);
        var model=kit.Body.Source;
        if(!shells.TryGetValue(sight.Unit,out var shell))shells.Add(sight.Unit,shell=kit.ContactProfile??new LostWeapon(model));
        if(!shell.Place(world,p.N(),member,out var landing))return;
        bool longRifle=model.WeaponType==Weapon.Sniper;
        Mesh mesh=null;
        if(!longRifle && !arms.TryGetValue(sight.Unit,out mesh))
        {
            mesh=owned.Keep(new Mesh());
            var pt=new Vector3[model.Mesh.Length];var uv=new Vector2[pt.Length];var n=new Vector3[pt.Length];
            foreach(int j in model.Gun)
            {
                var raw=model.Mesh[j];pt[j]=raw.Point.U();n[j]=raw.Normal.U();uv[j]=new(raw.UV.X,raw.UV.Y);
            }
            mesh.vertices=pt;mesh.uv=uv;mesh.normals=n;mesh.triangles=model.Gun;
            mesh.RecalculateBounds();mesh.RecalculateTangents();
            arms.Add(sight.Unit,mesh);
        }
        if(drop==null)
        {
            drop=new(){Part=owned.Make("dropped equipment",kit.Layer)};
            drop.Part.transform.SetParent(debris.transform,false);
            drop.Part.AddComponent<MeshFilter>();drop.Part.AddComponent<MeshRenderer>();items.Add(drop);
        }
        drop.Part.SetActive(false);
        var shellRenderer=drop.Part.GetComponent<MeshRenderer>();
        shellRenderer.enabled=!longRifle;
        if(longRifle && !drop.Exitus)drop.Exitus=kit.DisplayRifle(owned,drop.Part.transform);
        if(drop.Exitus)drop.Exitus.SetActive(longRifle);
        if(!longRifle)
        {
            drop.Part.GetComponent<MeshFilter>().sharedMesh=mesh;
            shellRenderer.sharedMaterial=kit.GunMaterial;
        }
        drop.Landing=landing;drop.DroppedAt=Time.time;drop.OnGround=false;
        drop.Settle(drop.DroppedAt);
        p=landing.Centre.U();
        if(Record.Inspect)
            Record.Event("fall",$"member={member} samples={landing.Samples} lift={landing.Snap:0.000} at={p}");
        drop.Kind=model.WeaponType;
        drop.Type=sight.Unit;drop.Member=member;drop.Expiry=Time.time+100;
        drop.Part.SetActive(true);
        Record.Event("drop",$"parent={parent} member={member} item={sight.Unit} at={p}");
    }
    void Signals(Vector3 eye,Control pilot)
    {
        var sim=Battle.Instance;
        if(sim==null || sim.CurrentTick==tick || Battle.MessageLog==null) return;
        tick=sim.CurrentTick;
        if(damageEvents && pilot.Bound)
        {
            try
            {
                var events=Battle.MessageLog.ReceiveAsList<DamageReceivedMessage>();
                int count=events?.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<DamageReceivedMessage>>()?.Count??0;
                for(int i=0;i<count;i++)
                {
                    var msg=events[i];
                    pilot.Attribute(msg.AttackerEntityId,msg.ReceiverEntityId,msg.Damage,tick);
                }
            }
            catch(Exception ex) { Record.Fault("damage messages",ex);damageEvents=false; }
        }
        if(memberEvents)
        {
            try
            {
                var events=Battle.MessageLog.ReceiveAsList<UnitMemberDeathIsCertainMessage>();
                int count=events?.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<UnitMemberDeathIsCertainMessage>>()?.Count??0;
                for(int i=0;i<count;i++)
                {
                    var msg=events[i];
                    if(seen.TryGetValue(msg.MemberEntityId,out var sight))
                        Corpse(msg.UnitEntityId,msg.MemberEntityId,sight,eye);
                }
            }
            catch(Exception ex) { Record.Fault("casualty messages",ex);memberEvents=false; }
        }
        if(deathEvents)
        {
            try
            {
                var events=Battle.MessageLog.ReceiveAsList<UnitRemovedMessage>();
                int count=events?.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<UnitRemovedMessage>>()?.Count??0;
                for(int i=0;i<count;i++)
                {
                    var m=events[i];
                    if(m.BattleSlotId!=game.LocalPlayerBattleSlotId || m.RemovalType!=EntityRemovalType.FatalDamage) continue;
                    foreach(var pair in seen) if(pair.Value.Parent==m.EntityId)
                        Corpse(m.EntityId,pair.Key,pair.Value,eye);
                }
            }
            catch(Exception ex) { Record.Fault("fatal removal messages",ex);deathEvents=false; }
        }
    }
    internal static bool Installed(int unit)
    {
        var upgrades=Battle.UpgradeSystem;
        if(upgrades==null) return false;
        var choices=upgrades.GetUpgradeSlots(unit);
        for(int i=0;choices!=null && i<choices.Length;i++)
        {
            var choice=choices[i];
            if(choice==null || !choice.IsInstalled()) continue;
            if(!Battle.BattleParticipantSystem.TryGetBattleSlotId(unit,out var owner)) continue;
            var opt=upgrades.GetUpgradeOption(owner,choice.SlottedUpgrade);
            if(opt!=null && opt.Identifier==upgrade) return true;
        }
        return false;
    }

    bool Price(Control pilot,out Charge price)
    {
        price=default;
        var service=Battle.UpgradeSystem;
        var slot=game.LocalPlayerBattleSlotId;
        if(!pilot.Valid() || pilot.Identifier!="unit_am_kasrkin" || service==null ||
           service.HasUpgradeInProgress(pilot.Id) || Installed(pilot.Id) ||
           !service.TryGetUpgradeOption(slot,upgrade,out var item) || item==null) return false;
        if(Record.Inspect) Record.Event("offer",$"unit={pilot.Id} item={item.Identifier} state={item.Status} reason={item.LockedReason}");
        var costs=new ModifiedResourceCostSet();
        service.GetUpgradeCost(slot,item.ModelId,costs);
        return Charge.Read(costs,0,out price);
    }
    bool Request(Control pilot)
    {
        var slot=game.LocalPlayerBattleSlotId;
        var service=Battle.UpgradeSystem;
        if(!pilot.Valid() || pilot.Identifier!="unit_am_kasrkin" || service==null ||
           service.HasUpgradeInProgress(pilot.Id) || Installed(pilot.Id)) return false;
        var options=new Il2CppSystem.Collections.Generic.List<UpgradeOptionModel>();
        if(!service.TryGetAvailableUpgradeOptions(slot,pilot.Id,options))
        {
            if(Record.Inspect) Record.Event("offer","zero available options unit="+pilot.Id);
            return false;
        }
        for(int j=0;j<options.Count;j++)
        {
            var item=options[j];
            if(Record.Inspect && item!=null) Record.Event("offer",$"unit={pilot.Id} option={item.Identifier}");
            if(item==null || item.Identifier!=upgrade || !service.HasUpgradeOption(pilot.Id,item.ModelId)) continue;
            var slots=service.GetUpgradeSlots(pilot.Id);
            for(int i=0;i<slots.Length;i++)
            {
                var spot=slots[i];
                if(spot==null || !spot.IsAvailable() ||
                   !spot.IsValidForStartUpgrade(StartUpgradeType.Install,item.SlotTag)) continue;
                if(!pilot.Valid() || !quoted || !Price(pilot,out var actual) || actual!=asking) return false;
                if(!actual.Funds(slot,out string missing))
                {
                    pilot.Tell("Plasma     "+missing,2.5f);
                    return false;
                }
                game.StartUpgrade(pilot.Id,slot,item.ModelId,spot.Id);
                pending=pilot.Id;until=Time.time+90;
                Record.Event("salvage","requested ordinary plasma upgrade for "+pending);
                return true;
            }
        }
        return false;
    }

    internal bool RequestHeld=>requested!=null;
    internal int Original {get;private set;}=-1;
    internal string Tick(Runner r,Control pilot,bool pressed,bool down,float dt)
    {
        Original=-1;
        if(pilot==null || pilot.Pending) return null;
        Signals(r.Eye.U(),pilot);
        if(Time.time>refresh)
        {
            refresh=Time.time+.18f;
            Sample(r.Eye.U());
            if(requested!=null)
            {
                if(pending==pilot.Id && pilot.Valid() && Installed(pending))
                {
                    requested.Part.SetActive(false);requested=null;
                    Record.Event("recovered","verified native upgrade "+pending);
                    pending=-1;
                    return plasma;
                }
                if(Time.time>until || pending!=pilot.Id) { requested=null;pending=-1; }
            }
        }
        Drop near=null;float best=2.3f;
        float now=Time.time;
        foreach(var d in items)
        {
            if(!d.Part.activeSelf) continue;
            if(d.Expiry<now) { d.Part.SetActive(false);continue; }
            d.Settle(now);
            if(!d.OnGround || requested!=null || pilot.Mounted) continue;
            var offset=d.Landing.Centre.U()-r.Eye.U();
            if(offset.magnitude>=best || Vector3.Dot(offset.normalized,r.Forward.U())<.68f) continue;
            bool same=pilot.Suited && pilot.SoldierId>=0 && Sling.Supported(r.Gun) && d.Kind==r.Gun;
            bool upgradeHere=pilot.Identifier=="unit_am_kasrkin" && d.Type==plasma && r.Gun!=Weapon.Plasma;
            if(pilot.Bound && !same && !upgradeHere) continue;
            if(world.Reach(r.Eye,offset.normalized.N(),offset.magnitude,0)<offset.magnitude-.16f) continue;
            near=d;best=offset.magnitude;
        }
        if(near!=trying)
        {
            quoted=false;
            if(Record.Inspect && near!=null)
                Record.Event("withinReach",$"squad={pilot.Id} part={near.Member} type={near.Type} distance={best:0.00}");
        }
        if(near!=trying || !down) held=0;
        trying=near;
        if(near==null) return null;
        if(!pilot.Bound)
        {
            pilot.Tell("G  Pick up "+suits.Take(near.Type).Body.Source.WeaponType+"     Free walk",.2f);
            if(!pressed) return null;
            near.Part.SetActive(false);
            Record.Event("recovered","free walk "+near.Type+" from member "+near.Member);
            return near.Type;
        }
        if(pilot.Suited && near.Kind==r.Gun && Sling.Supported(r.Gun))
        {
            if(r.Loading || r.Climbing || r.Dodging || !pilot.Valid())return null;
            pilot.Tell("G   Recover "+r.Gun+"   /   same weapon as this soldier",.22f);
            if(!pressed)return null;
            Original=near.Member;
            near.Part.SetActive(false);
            Record.Event("recovered",$"field unit={pilot.Id} soldier={pilot.SoldierId} item={near.Type} from={near.Member} kind={r.Gun}");
            return near.Type;
        }
        if(near.Type!=plasma || pilot.Identifier!="unit_am_kasrkin")return null;
        if(!quoted && (pressed || down && held==0))
        {
            quoted=Price(pilot,out asking);
            if(quoted && !asking.Funds(game.LocalPlayerBattleSlotId,out string missing))
            {
                quoted=false;held=-1;
                pilot.Tell("Plasma     "+missing+"     /     "+asking,2.5f);
                return null;
            }
        }
        if(held<0 && down) return null;
        pilot.Tell(quoted?"Hold G   Plasma     "+asking:pressed?"No available plasma price    V  Check upgrades":"G   Check plasma upgrade cost",.25f);
        if(!quoted) {if(down) held=-1;return null;}
        if(down && held>=0)
        {
            held+=dt;
            if(held>.82f)
            {
                held=-1;
                if(Request(pilot)) { requested=near;pilot.Tell("Plasma upgrade requested"); }
                else pilot.Tell("No eligible upgrade slot");
            }
        }
        return null;
    }
}
