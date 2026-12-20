using System.Collections.Generic;
using System.Linq;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Ports;

namespace Btd6Mcp.Core.Helpers;

/// <summary>
/// The game allows one Tier 5 per Upgrade Path per Tower Type per Match. Its tower lens reports a
/// taken Tier 5 the same as a Profile lock (<c>IsUpgradeLocked</c>, seen live in 58.2 through
/// get_tower; research 07), or possibly as blocked (<c>IsUpgradeBlocked</c>). With the board in hand,
/// a refused step to Tier 5 that another Tower of the type already holds is reported as
/// <see cref="RejectionReasons.Tier5Taken"/>, naming that Tower.
/// </summary>
public static class TierFiveRule
{
    /// <summary>
    /// Reads <paramref name="lenses"/>, adding the board when the tower lens is read, and classifies
    /// the tower lens's taken Tier 5s. Every read of the tower lens goes through here.
    /// </summary>
    public static Observation Observe(IGameWorld world, LensSet lenses)
    {
        var withBoard = lenses.Lenses.Contains(Lenses.Tower) && !lenses.Lenses.Contains(Lenses.Board)
            ? lenses with { Lenses = lenses.Lenses.Append(Lenses.Board).ToList() }
            : lenses;
        var obs = world.Observe(withBoard);
        return obs.Tower is { } tower ? obs with { Tower = Classify(tower, obs.Board?.Towers) } : obs;
    }

    /// <summary>The one wording of a taken Tier 5, as in "only one MOAB Eliminator per Match: Bomb Shooter #47726 has it".</summary>
    public static string Taken(string tier5Name, string towerTypeName, int heldBy) =>
        $"only one {tier5Name} per Match: {towerTypeName} #{heldBy} has it";

    private static bool MayBeTaken(UpgradePathView p) =>
        p.Tier == 4 && p.Reason is RejectionReasons.Locked or RejectionReasons.TierBlocked;

    private static TowerDetailView Classify(TowerDetailView tower, IReadOnlyList<TowerView>? board)
    {
        if (board is null || !tower.Paths.Any(MayBeTaken)) return tower;
        var paths = tower.Paths.Select(p =>
        {
            if (!MayBeTaken(p)) return p;
            var holder = board.FirstOrDefault(o => o.Id != tower.Id && o.Type == tower.Type
                                                   && UpgradePlanner.TryParse(o.Tiers, out var tiers) && tiers[p.Path] == 5);
            return holder is null ? p : p with { Reason = RejectionReasons.Tier5Taken, HeldBy = holder.Id };
        }).ToList();
        return tower with { Paths = paths };
    }
}
