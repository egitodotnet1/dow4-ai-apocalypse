namespace Princeps.Transit;

// No identity can be invented from a squad slot. A seated, bound player has
// priority over service art and may never fall through to an unrelated avatar.
internal enum SeatRole { Empty, Service, Free, Bound }

internal readonly record struct Duty(bool Allowed,bool Automatic,bool InService,
    bool Player,bool HasCustody,bool Bound,bool Changing,bool Locked)
{
    internal SeatRole Role()
    {
        if(!Allowed)return SeatRole.Empty;
        if(Automatic)return Player||!InService?SeatRole.Empty:SeatRole.Service;
        if(!Player||!HasCustody||Changing)return SeatRole.Empty;
        if(Bound)return SeatRole.Bound;
        return Locked?SeatRole.Empty:SeatRole.Free;
    }
}
