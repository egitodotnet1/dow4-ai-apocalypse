namespace NorthVandea;

// West and south use identical machinery, with separate collider handles.
// Reconcile the native collider and route revision before reporting success.
public enum GateId { West, South }
public enum GatePhase { Sealed, Lowering, Open, Securing, Raising, Breaching, Breached }
public interface IPassage
{
    bool IsOccupied(GateId id);
    bool TryBlock(GateId id);
    bool TryClear(GateId id);
}

// A deferred mesh update needs separate confirmation before the gate can rise.
public interface IDeferredPassage : IPassage
{
    bool BlockConfirmed(GateId id);
}

public readonly record struct GatePose(GateId Id, GatePhase Phase, int Integrity,
                                       bool Passable, double OffsetY, bool Visible);

public sealed class Gate
{
    public GateId Id { get; }
    public int Integrity { get; private set; } = 100;
    public GatePhase Phase { get; private set; } = GatePhase.Sealed;
    public bool Passable => Phase==GatePhase.Open || Phase==GatePhase.Breached;
    private readonly IPassage road;
    private double travel;
    public double TravelSeconds { get; }
    public GatePose Snapshot()
    {
        double f=travel*travel*(3-2*travel);
        return new GatePose(Id,Phase,Integrity,Passable,-50.25*f,Integrity>0);
    }

    // Bind only once the initial closed collider has been verified by the host.
    public Gate(GateId id,IPassage existingBlock,double travelSeconds=.85)
    {
        if(!System.Enum.IsDefined(id) || !(travelSeconds>0) || !double.IsFinite(travelSeconds))
            throw new System.ArgumentOutOfRangeException();
        Id=id;
        TravelSeconds=travelSeconds;
        road=existingBlock ?? throw new System.ArgumentNullException(nameof(existingBlock));
    }

    public bool Operate(int issuer)
    {
        if(issuer!=Survey.Defender || Integrity==0) return false;
        if(Phase==GatePhase.Sealed)
        {
            Phase=GatePhase.Lowering;
            return true;
        }
        if(Phase!=GatePhase.Open || road.IsOccupied(Id) || !road.TryBlock(Id)) return false;
        Phase=road is IDeferredPassage ? GatePhase.Securing : GatePhase.Raising;
        return true;
    }

    // At fraction 1 the entire header is below the sill.
    public bool Advance(double elapsedSeconds)
    {
        if(!double.IsFinite(elapsedSeconds) || elapsedSeconds<0) return false;
        if(Phase==GatePhase.Securing)
        {
            if(road is not IDeferredPassage pending || !pending.BlockConfirmed(Id) ||
                road.IsOccupied(Id)) return false;
            Phase=GatePhase.Raising;
        }
        double change=elapsedSeconds/TravelSeconds;
        if(Phase==GatePhase.Raising)
        {
            if(road.IsOccupied(Id))return false;
            travel=System.Math.Max(0,travel-change);
            if(travel>1e-8)return false;
            travel=0;
            Phase=GatePhase.Sealed;
            return true;
        }
        if(Phase!=GatePhase.Lowering && Phase!=GatePhase.Breaching)return false;
        travel=Phase==GatePhase.Breaching ? 1 : System.Math.Min(1,travel+change);
        if(travel<1-1e-8)return false;
        travel=1;
        if(!road.TryClear(Id))return false;
        Phase=Integrity==0 ? GatePhase.Breached : GatePhase.Open;
        return true;
    }

    public bool EndTravel()=>Advance(TravelSeconds);

    // The host resolves enemy damage before calling. Never repair a breach.
    public bool Hit(int percent)
    {
        if(percent<=0 || Phase!=GatePhase.Sealed) return false;
        Integrity=System.Math.Max(0,Integrity-percent);
        if(Integrity==0) Phase=GatePhase.Breaching;
        return true;
    }

    public bool Repair(int issuer,int percent)
    {
        if(issuer!=Survey.Defender || Phase!=GatePhase.Sealed || Integrity>=100 || percent<=0)
            return false;
        Integrity+=System.Math.Min(100-Integrity,percent);
        return true;
    }
}

// The host supplies the authenticated slot, a commissioned pad and the ground hit.
// Site 0 is free aim. Site numbers label shortcuts and have no bearing on ownership.
public readonly record struct BarrageTarget(int Site, double X, double Z)
{
    public double UnityZ => -Z;
}

public static class YardBarrage
{
    public static bool WithinRange(double distance) =>
        double.IsFinite(distance) && distance>=Survey.BarrageMinimum &&
        distance<=Survey.BarrageLimit+1e-7;

    public static bool OnMap(double x,double z) =>
        System.Math.Abs(x)<=Survey.FieldMetres*.5 && System.Math.Abs(z)<=Survey.FieldMetres*.5;

    // Test horizontal reach. Ground height affects the trajectory, never the aim radius.
    public static bool TryAimGround(int slot,int pad,double x,double z,out BarrageTarget target)
    {
        target=default;
        if(slot!=Survey.Defender || pad<1 || pad>Survey.PadCount || !OnMap(x,z)) return false;
        var a=Survey.Pad(pad);
        double dx=x-a.X,dz=z-a.Z;
        if(!WithinRange(System.Math.Sqrt(dx*dx+dz*dz))) return false;
        target=new BarrageTarget(0,x,z);
        return true;
    }

    public static bool TryUnityGround(int slot,int pad,double x,double unityZ,out BarrageTarget target)
        => TryAimGround(slot,pad,x,-unityZ,out target);

    public static bool TryAimSite(int slot,int pad,int site,out BarrageTarget target)
    {
        target=default;
        if(site<1 || site>Survey.SiteCount) return false;
        var p=Survey.Site(site);
        if(!TryAimGround(slot,pad,p.X,p.Z,out var hit)) return false;
        target=hit with { Site=site };
        return true;
    }

    // Bit zero represents A01. Only the caller's present and enabled guns are considered.
    public static ulong EligiblePads(int slot,ulong available,double x,double z)
    {
        ulong mask=0;
        for(int pad=1;pad<=Survey.PadCount;pad++)
        {
            ulong bit=1UL<<(pad-1);
            if((available&bit)!=0 && TryAimGround(slot,pad,x,z,out _)) mask|=bit;
        }
        return mask;
    }
}

public static class TitanAccess
{
    // Pass resolved team identities for the three sites, zero means neutral.
    public static bool CanOrder(int team, int vault, int temple, int snow)
        => team>0 && (team==vault || team==temple || team==snow);
}

