namespace Princeps.Field;

// The Guard production system publishes a selectable actor before it finishes
// walking down the ramp. A standing or fighting squad may reject a specific
// command for many reasons. Only a confirmed departure blocks those squads.
public readonly record struct Departure(bool Traversing,bool InTransit,bool OnRamp,
    bool Waiting,bool HasState,bool Locked,bool Accepts,bool CanExecute)
{
    public bool Exiting=>Traversing || InTransit || OnRamp;
    public bool Hold(bool freshRecruit)=>Exiting ||
        (freshRecruit && (Waiting || HasState && Locked || !Accepts && !CanExecute));
}
