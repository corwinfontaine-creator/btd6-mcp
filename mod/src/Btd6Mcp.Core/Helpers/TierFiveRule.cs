using System.Collections.Generic;
using System.Linq;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Core.Helpers;

/// <summary>
/// The game allows one Tier 5 per Upgrade Path per Tower Type per Match, and its
/// <c>IsUpgradeLocked</c> reports a taken Tier 5 the same as a Profile lock (live, 58.2). With the
/// board in hand, a locked step to Tier 5 that another Tower of the type already holds is reported
/// as <see cref="RejectionReasons.Tier5Taken"/>, naming that Tower.
/// </summary>
public static class TierFiveRule
{
    public static TowerDetailView Classify(TowerDetailView tower, IReadOnlyList<TowerView>? board)
    {
        if (board is null || tower.Paths.All(p => p.Reason != RejectionReasons.Locked || p.Tier != 4)) return tower;
        var paths = tower.Paths.Select(p =>
        {
            if (p.Reason != RejectionReasons.Locked || p.Tier != 4) return p;
            var holder = board.FirstOrDefault(o => o.Id != tower.Id && o.Type == tower.Type
                                                   && UpgradePlanner.TryParse(o.Tiers, out var tiers) && tiers[p.Path] == 5);
            return holder is null ? p : p with { Reason = RejectionReasons.Tier5Taken, HeldBy = holder.Id };
        }).ToList();
        return tower with { Paths = paths };
    }
}
