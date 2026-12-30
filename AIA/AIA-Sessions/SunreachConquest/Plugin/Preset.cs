// Copyright (c) 2026 Demeisen. See LICENSE and component notices.
namespace Princeps.Ground;

// Immutable map-scoped rules. No global preferences, player profile or disk state.
internal static class Preset
{
    internal const string Map = "AIA_CalderaDuel_mp_2p_01";
    internal const string Title = "Sunreach | Conquest";
    internal const string Summary = "Solo Conquest. Space Marines or installed Guard vs Very Hard Orks. Hold three stations to fire the Castigator. V deploys or changes view. Shift+V returns to RTS. F8 opens deployment.";
    internal static bool UseGuard(bool offered, bool hasPlanner) => offered && hasPlanner;
    internal const float Settle = .35f;
    internal static bool Own(string scenario, bool multiplayer, bool skirmish) =>
        !multiplayer && skirmish && scenario == Map;
    internal static bool Ready(bool humanWest, bool aiEast, bool home, bool ork,
        bool veryHard, bool fogWest, bool fogEast, int westTeam, int eastTeam) =>
        humanWest && aiEast && home && ork && veryHard && fogWest && fogEast &&
        westTeam == 1 && eastTeam == 2;
}
