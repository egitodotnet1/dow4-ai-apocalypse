using System;
using System.Collections.Generic;
using System.Linq;

namespace NorthVandea;

// Run exclusively on the authoritative simulation thread. Seat numbers are 1..22.
// Arm and hold do not touch ownership, support guns elsewhere, ammunition or costs.
public interface IGunModel
{
    long Instance { get; }
    int DisableRequests { get; }
    void Hold();
    void Release();
}

public readonly record struct PaidSite(int Tower, int Entity, int Slot, int Requisition,
    int Power, bool MarsPatternAtOrder, bool Completed, string Structure, double X, double Z);

public enum OrderResult
{
    Applied, AlreadySet, InvalidSite, UnknownEntity, WrongSlot, Rebound,
    Incomplete, OtherSystemHolding, Failed, NeedsReview
}

public sealed class Casemates
{
    private sealed class Link
    {
        public readonly int Entity;
        public readonly long[] Keys;
        public bool Holding;
        public bool Fault;
        public Link(int entity, long[] keys)
        {
            Entity = entity;
            Keys = keys;
        }
    }

    private readonly Dictionary<int,Link> links = new();
    public int Occupied => links.Count;
    public bool IsCommissioned(int seat) => links.ContainsKey(seat);
    public bool IsRequestedOn(int seat) =>
        links.TryGetValue(seat, out var link) && !link.Holding && !link.Fault;
    public bool HasFault(int seat) => links.TryGetValue(seat, out var link) && link.Fault;

    // Only the native paid completion event may furnish this ticket. No second debit.
    public OrderResult Commission(PaidSite paid, IReadOnlyList<IGunModel> guns)
    {
        if (paid.Slot != Survey.Defender) return OrderResult.WrongSlot;
        if (!paid.Completed || !paid.MarsPatternAtOrder ||
            paid.Requisition != Survey.Requisition || paid.Power != Survey.Power)
            return OrderResult.Incomplete;
        if (paid.Entity <= 0 || paid.Structure != Survey.Structure ||
            !Survey.Matches(paid.Tower,paid.X,paid.Z)) return OrderResult.InvalidSite;
        if (links.ContainsKey(paid.Tower) || links.Values.Any(x => x.Entity == paid.Entity))
            return OrderResult.Rebound;
        var keys = Keys(guns);
        if (keys == null || links.Values.Any(s => s.Keys.Intersect(keys).Any()))
            return OrderResult.Rebound;
        var link = new Link(paid.Entity,keys);
        var reply = Change(link,guns,true);
        if (reply == OrderResult.Applied || reply == OrderResult.NeedsReview)
            links.Add(paid.Tower,link);
        return reply;
    }

    public OrderResult Order(int issuer,int tower,int entity,bool on,IReadOnlyList<IGunModel> guns)
    {
        if (issuer != Survey.Defender) return OrderResult.WrongSlot;
        if (!links.TryGetValue(tower,out var site) || site.Entity != entity)
            return OrderResult.UnknownEntity;
        var keys = Keys(guns);
        if (keys == null || !site.Keys.SequenceEqual(keys)) return OrderResult.Rebound;
        if (site.Fault) return OrderResult.NeedsReview;
        return Change(site,guns,!on);
    }

    // Call only after the game confirms the old entity is gone. Never touch a recycled ID.
    public bool ForgetDestroyed(int tower,int oldEntity)
    {
        return links.TryGetValue(tower,out var s) && s.Entity==oldEntity && links.Remove(tower);
    }

    private static long[] Keys(IReadOnlyList<IGunModel> guns)
    {
        if (guns == null || guns.Count==0 || guns.Any(g => g==null || g.Instance==0))
            return null;
        var ids=guns.Select(g=>g.Instance).OrderBy(x=>x).ToArray();
        return ids.Distinct().Count()==ids.Length ? ids : null;
    }

    private static OrderResult Change(Link link,IReadOnlyList<IGunModel> guns,bool hold)
    {
        // The driver owns exactly one disable request per model when held.
        int[] counters;
        try { counters=guns.Select(g=>g.DisableRequests).ToArray(); }
        catch (InvalidOperationException) { return Quarantine(link); }
        // The native count must include the hold we own. A missing or unreadable counter
        // makes this seat unsafe even for a repeat order or a first commission.
        if (counters.Any(x => x<0 || x==int.MaxValue || (link.Holding && x==0)))
            return Quarantine(link);
        if (link.Holding==hold)
            return !hold && counters.Any(x=>x>0) ? OrderResult.OtherSystemHolding : OrderResult.AlreadySet;
        int delta=hold ? 1 : -1;
        int touched=-1;
        try
        {
            for (int k=0;k<guns.Count;k++)
            {
                touched=k;
                if (hold) guns[k].Hold(); else guns[k].Release();
                if (guns[k].DisableRequests!=counters[k]+delta)
                    throw new InvalidOperationException("Counter did not follow the command");
            }
        }
        catch (Exception)
        {
            link.Fault=!RollBack(guns,counters,touched,delta);
            return link.Fault ? OrderResult.NeedsReview : OrderResult.Failed;
        }
        link.Holding=hold;
        return !hold && counters.Any(c=>c>1) ? OrderResult.OtherSystemHolding : OrderResult.Applied;
    }

    private static OrderResult Quarantine(Link link)
    {
        link.Fault=true;
        return OrderResult.NeedsReview;
    }

    private static bool RollBack(IReadOnlyList<IGunModel> guns,int[] prior,int end,int delta)
    {
        bool ok=true;
        for (int i=end;i>=0;i--)
        {
            try
            {
                if (guns[i].DisableRequests==prior[i]+delta)
                {
                    if (delta>0) guns[i].Release(); else guns[i].Hold();
                }
                ok &= guns[i].DisableRequests==prior[i];
            }
            catch (Exception) { ok=false; }
        }
        return ok;
    }
}

