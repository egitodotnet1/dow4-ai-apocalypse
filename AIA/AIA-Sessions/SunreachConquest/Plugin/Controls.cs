// Copyright (c) 2026 Demeisen. See LICENSE and component notices.
namespace Princeps.Ground;

internal enum ViewCommand { None, Enter, Rotate, Return }

internal static class ConquestControls
{
    // During input capture, ignore held triggers but preserve a rapid second V.
    internal static Pad Primed(in Pad routed) =>
        new(routed.Pressed & Button.View, Button.None, 0, 0, 0);

    // Sample the V edge once. Holding Shift later cannot turn a camera change
    // into an unintended handback. This is shared by boots, tank and cockpit.
    internal static ViewCommand Decide(bool active, bool vPressed, bool shift)
    {
        if (!vPressed) return ViewCommand.None;
        if (shift) return ViewCommand.Return;
        return active ? ViewCommand.Rotate : ViewCommand.Enter;
    }

    internal static Pad Route(in Pad physical, bool active, out ViewCommand command)
    {
        command = Decide(active, physical.Tap(Button.Switch), physical.IsDown(Button.Sprint));
        var down = physical.Pressed & ~(Button.Switch | Button.View);
        if (command == ViewCommand.Rotate) down |= Button.View;
        return physical with { Pressed = down };
    }
}
