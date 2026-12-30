// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Custom traces are private to a single offline battle. The visual sources are accepted Chaos skin leases.
using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using KingArt.VisualWeapon;
using KingArt.Events;
using N=System.Numerics.Vector3;
using Abstract=KingArt.VisualWeapon.AbstractVisualWeapon;
namespace Demeisen.Chaos;
internal static partial class Ordnance {
    static readonly Volley history=new();
    static readonly Lines rays=new();
    internal static readonly HashSet<Carrier> Edges=new();
    static int generation=-1;
    static readonly List<Trace> running=new();
    static readonly Dictionary<(int member,int barrel,string kind),float> contacts=new();
    static StreamWriter report;
    static FireWindow recording;
    static bool painted;
    // Optional managed listener in the private reviewer. The game camera stays player-controlled.
    internal static Action<int,int,int,string,N,N,N,float,float,int> OnProjectile {get;set;}
    static float next;
    static void FileOpen(){
        if(report!=null)return;
        try{
            var p=Path.Combine(Plugin.Dir,"QA");
            if(!Directory.Exists(p))return;
            string name="Fire-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff",CultureInfo.InvariantCulture)+".tsv";
            report=new StreamWriter(Path.Combine(p,name),false,new System.Text.UTF8Encoding(false));
            recording=new FireWindow();
            report.WriteLine("event\tgeneration\tserial\tgameTime\ttick\tlaunchTick\towner\tsquad\tmember\tmodel\tunit\tpurchase\tkit\tweapon\tbarrel\tsocket\thost\tfamily\tpresentation\tmethod\ttarget\thitEntity\tmatch\tdamageSignal\tmaterial\toriginX\toriginY\toriginZ\ttargetX\ttargetY\ttargetZ\tsecondX\tsecondY\tsecondZ");
        }catch(Exception e){StopLog("fire log",e);}
    }
    static void StopLog(string stage,Exception error=null){
        var writer=report;var stats=recording;
        report=null;recording=null;
        try{writer?.Dispose();}
        catch(Exception fault){Plugin.Warn("fire log close",fault);}
        if(error!=null)Plugin.Warn(stage,error);
        if(stats!=null&&(stats.Closed||stats.Pending!=0||error!=null))
            Plugin.Logbook.LogInfo($"Chaos | QA fire summary selected={stats.Count} geometryPending={stats.Geometry} impactPending={stats.Terminal} firstExcludedTick={stats.FirstExcludedTick} meleePending={stats.Melee} omitted={stats.Omitted} limit={FireWindow.Limit} writeError={error!=null}");
    }
    static void FlushLog(){
        try{report?.Flush();}
        catch(Exception e){StopLog("fire log flush",e);}
    }
    static void Note(string kind,Salvo s,string link="",int actual=-1,float damage=0,string mat="",N? point=null){
        if(s==null)return;
        var z=s.From;var c=z.Id;var plan=z.Gear;
        if(reported.Count<512&&reported.Add($"{kind}|{plan.Plan.unit}|{z.Ammo.family}|{s.Method}"))
            Plugin.Logbook.LogInfo($"Chaos | {kind} {plan.Plan.unit} {plan.Authority} {z.Host} -> {z.Ammo.family} {s.Method} muzzle={z.Nozzle} barrel={c.Barrel} source={c.Owner} target={s.Target} {link}");
        if(report==null)return;
        try{
            int observedTick=Tick();
            if(!recording.Include(kind,s.Serial,s.Method,observedTick)){
                if(recording.Omitted==1)
                    Plugin.Logbook.LogInfo($"Chaos | QA fire cutoff generation={c.Round} tick={recording.FirstExcludedTick} serial={s.Serial} firstSkipped={kind} selected={recording.Count} geometryPending={recording.Geometry} impactPending={recording.Terminal}");
                return;
            }
            string art=s.Method=="native"?z.Ammo.shot:"Chaos."+z.Ammo.family;
            var p=s.Initial;var q=point??s.End;
            var record=FormattableString.Invariant($"{kind}\t{c.Round}\t{s.Serial}\t{Time.time:F4}\t{observedTick}\t{s.Tick}\t{c.Owner}\t{z.Squad}\t{z.Member}\t{z.Model}\t{plan.Plan.unit}\t{plan.Authority}\t{plan.Fit?.kit}\t{c.Weapon}\t{c.Barrel}\t{z.Nozzle}\t{z.Host}\t{z.Ammo.family}\t{art}\t{s.Method}\t{s.Target}\t{actual}\t{link}\t{damage:F3}\t{mat}\t{p.X:F4}\t{p.Y:F4}\t{p.Z:F4}\t{q.X:F4}\t{q.Y:F4}\t{q.Z:F4}");
            if(kind=="flightMesh"&&s.Visual!=null&&s.Visual.Twin(out _)){
                var q2=s.Visual.Secondary.Value;
                record+=FormattableString.Invariant($"\t{q2.X:F4}\t{q2.Y:F4}\t{q2.Z:F4}");
            }else record+="\t\t\t";
            report.WriteLine(record);
            if(recording.Count%24==1||recording.Closed&&recording.Pending==0)report.Flush();
        }catch(Exception e){StopLog("shot record",e);}
    }
    internal static void Reset(){
        running.Clear();history.Clear();nodes.Clear();contacts.Clear();
        WarpView.ForgetTraces();painted=false;
        StopLog("fire log reset");
    }
    sealed class Trace {
        internal Flight Beam;
        internal Transform Port,Mate;
        internal Salvo Entry;
        internal NozzleJet Jet;
        internal List<Salvo> Pending;
        internal bool First=true;
    }
    static bool CanDraw(N a,N b){
        if(running.Count>=288||!Lines.Valid(a)||!Lines.Valid(b))return false;
        float metres=N.DistanceSquared(a,b);
        if(metres<.0001f||metres>1500f*1500f)return false;
        return Camera.main&&WarpView.AllowTraces();
    }
    static Transform SecondMuzzle(Salvo s,Transform primary) {
        var shooter=s.From;
        if(shooter.Ammo.family!="MultiMelta"||shooter.Nozzle<0||!primary)return null;
        var c=Arsenal.Find(shooter.Member,primary)??Arsenal.Find(shooter.Squad,primary);
        if(c==null||c.Serial!=shooter.Model||c.Active?.Fit!=shooter.Gear.Fit||!c.Visible||!c.Alive)return null;
        if(c.Port("MultiMelta",shooter.Id.Barrel)!=primary)return null;
        var second=c.Port("MultiMelta",shooter.Id.Barrel^1);
        return second==primary?null:second;
    }
    static void Shoot(Salvo s,Transform port,float span){
        var f=new Flight(s.From.Ammo,s.Serial,s.Initial,s.End,s.Born,span);
        if(s.Stream&&f.R.Beam||s.Stream&&f.R.delivery=="flame"){
            f.Continuous=true;f.Hold=Math.Clamp(span>0?span:f.Hold,.055f,21);
        }
        s.Visual=f;
        if(NozzleJet.Uses(s)){
            for(int j=running.Count-1;j>=0;j--){
                var t=running[j];
                if(t.Jet==null||!t.Jet.TryJoin(s))continue;
                if(port)t.Port=port;
                if(report!=null){
                    t.Pending??=new List<Salvo>(4);
                    if(t.Pending.Count<16)t.Pending.Add(s);
                }
                return;
            }
            var jet=new NozzleJet(s);
            if(port){
                var scale=port.lossyScale;
                float unit=Math.Min(Math.Abs(scale.x),Math.Min(Math.Abs(scale.y),Math.Abs(scale.z)));
                if(float.IsFinite(unit)&&unit>.001f)jet.Plume.Bore*=unit;
            }
            running.Add(new Trace{Beam=jet.Plume,Port=port,Entry=s,Jet=jet});
            return;
        }
        running.Add(new Trace{Beam=f,Port=port,Mate=SecondMuzzle(s,port),Entry=s});
    }
    static void Contact(Salvo s,N p){
        if(running.Count>=288||!Lines.Valid(p)||!WarpView.AllowTraces())return;
        float now=Time.time;
        var r=s.From.Ammo;
        // A stream may emit a simulation hit every tick. Keep plume density independent of tick rate.
        var k=(s.From.Member>=0?s.From.Member:s.From.Squad,s.From.Id.Barrel,r.family);
        if(contacts.TryGetValue(k,out var cutoff)&&now<cutoff)return;
        var h=new Flight(r,s.Serial,s.Initial,p,now){Contact=true};
        contacts[k]=now+(h.Phosphor?.41f:r.delivery=="flame"?.19f:r.Beam?.09f:.008f);
        running.Add(new Trace{Beam=h,Entry=s});
    }
    internal static void Draw(){
        if(!options)return;
        if(generation!=Arsenal.Generation){
            Reset();generation=Arsenal.Generation;
            if(Arsenal.Ready)FileOpen();
            next=0;
        }
        if(!Arsenal.Ready)return;
        float now=Time.time;
        if(now>=next){
            next=now+.27f;
            history.Prune(now);
            if(contacts.Count>2048)contacts.Clear();
            FlushLog();
        }
        if(!Arsenal.Engaged&&running.Count==0&&Edges.Count==0&&!painted)return;
        try{Resolve();}catch(Exception e){Plugin.Warn("native projectile sets",e);}
        if(!WarpView.AllowTraces()||running.Count==0&&Edges.Count==0&&!painted)return;
        var cam=Camera.main;
        if(!cam)return;
        var tr=cam.transform;
        rays.Reset(V(tr.position),V(tr.right),V(tr.up));
        for(int i=running.Count-1;i>=0;i--){
            var p=running[i];var f=p.Beam;
            if(f.Suppressed||p.Jet!=null&&!p.Jet.Update(now)||now-f.Time>=f.Duration){
                running.RemoveAt(i);continue;
            }
            if(!f.Contact&&p.Port&&(p.First||f.R.Beam||f.R.delivery=="flame")){
                f.A=V(p.Port.position);
                if(p.Mate)f.Secondary=V(p.Mate.position);
                else f.Secondary=null;
                if(p.First)p.Entry.Initial=f.A;
            }
            if(!f.Contact&&f.Continuous)f.B=p.Entry.End;
            int start=rays.Count;
            var tap=OnProjectile;
            f.Inspect=tap!=null&&f.Moving&&!f.Contact;
            try{f.Draw(rays,now);}catch(Exception e){f.Suppressed=true;Plugin.Warn("trajectory "+f.R.family,e);}
            if(f.Inspect&&f.Measured>0&&rays.Count>start){
                var s=p.Entry;
                try{tap(s.Serial,s.From.Squad,s.From.Member,f.R.family,f.A,f.Centre,f.B,f.Nominal,f.Measured,rays.Count-start);}
                catch(Exception e){OnProjectile=null;Plugin.Warn("projectile observer",e);}
            }
            if(p.Jet!=null&&p.Pending?.Count>0&&rays.Count>start){
                foreach(var item in p.Pending)
                    Note("flameFeed",item,p.Entry.Serial.ToString(CultureInfo.InvariantCulture),point:f.B);
                p.Pending.Clear();
            }
            if(p.First&&rays.Count>start){
                if(report!=null)Note(f.Contact?"contactMesh":"flightMesh",p.Entry,point:f.B);
                p.First=false;
            }
        }
        foreach(var actor in Edges){
            if(rays.Count>Lines.Capacity-3000)break;
            try{actor.LightEdge(rays,now);}catch(Exception ex){Plugin.Warn("blade "+actor.Unit,ex);}
        }
        WarpView.Flush(rays);painted=rays.Count!=0;
    }
}

