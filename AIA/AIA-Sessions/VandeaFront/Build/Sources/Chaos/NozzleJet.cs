// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
namespace Demeisen.Chaos;
// Each opening in the articulated jaw keeps its own jet. Only repeated samples
// on the same physical outlet share gas. The simulation still owns every
// attack, target, release and hit. Paid replacement weapons stay separate.
internal sealed class NozzleJet {
    internal readonly Salvo Origin;
    internal readonly Flight Plume;
    Salvo pulse,hose;
    internal int Samples{get;private set;}
    internal static bool Uses(Salvo x)=>x?.From?.Gear?.Plan?.unit=="unit_cha_dreadnought"&&
        x.From.Gear.Fit?.kit=="brute.base"&&(uint)x.From.Nozzle<2&&x.From.Ammo?.family=="HeavyFlame"&&
        x.From.Ammo.delivery=="flame"&&x.Method=="custom"&&x.Visual!=null;
    internal NozzleJet(Salvo first){
        Origin=first;
        Plume=new Flight(first.From.Ammo,first.Serial,first.Initial,first.End,first.Born);
        Plume.Column=new Flight.Trail();
        Plume.Bore=first.From.Nozzle==0?.145f:.069f;
        Plume.Width=first.From.Nozzle==0?1f:.58f;
        Plume.Column.Add(first.Born,first.Initial,first.End);
        Add(first);
    }
    public bool TryJoin(Salvo row){
        if(!Uses(row)||Plume.Suppressed||row.Born<Origin.Born||!Alive(row.Born))return false;
        if(row.Born>Math.Max(End(pulse),End(hose))+.08f)return false;
        var a=Origin.From;var b=row.From;
        if(a.Id.Round!=b.Id.Round||a.Squad!=b.Squad||a.Member!=b.Member||a.Model!=b.Model||
            a.Nozzle!=b.Nozzle||a.Gear.Authority!=b.Gear.Authority)return false;
        Add(row);
        return true;
    }
    void Add(Salvo row){
        if(row.Stream)hose=row;else pulse=row;
        Samples++;
    }
    static float End(Salvo row)=>row==null||row.Visual.Suppressed?float.NegativeInfinity:row.Born+row.Visual.Hold;
    bool Alive(float time)=>time<Math.Max(End(pulse),End(hose))+Plume.Travel;
    internal bool Update(float time){
        float hot=End(pulse),stream=End(hose);
        if(!Alive(time)||Plume.Suppressed)return false;
        // A live sustained attack owns the nozzle, including retargets. After
        // release, fall back to the newest live burst and let the parcels cool.
        bool activeStream=stream>=time;
        Salvo current=activeStream||hot<time&&stream>hot?hose:pulse;
        if(current==null)return false;
        Plume.Hold=Math.Max(hot,stream)-Plume.Time;
        Plume.B=current.Stream?current.End:current.Visual.B;
        return true;
    }
}
