// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
namespace Demeisen.F30.Interior;

// Owned by exactly one mounted occupant. No static state or shared locomotion clock.
internal sealed class Duty
{
    internal readonly Course Route = new();
    internal readonly Stride Feet = new();
    internal int Fires { get; private set; }
    internal int Hits { get; private set; }

    internal void Fired()
    {
        Route.Fire();
        ++Fires;
    }

    internal void Impact(double force)
    {
        Route.Hit(force);
        ++Hits;
    }

    internal void Advance(double seconds,double heat) => Route.Advance(seconds,heat,Feet);
}
