using System.Collections.Generic;
using System.Linq;

namespace Btd6Mcp.Core.Helpers;

/// <summary>The outcome of <see cref="UpgradePlanner.Plan"/>.</summary>
public abstract record UpgradePlan
{
    private UpgradePlan() { }

    /// <summary>The Upgrade Path (0 top, 1 middle, 2 bottom) of each purchase, in order.</summary>
    public sealed record Steps(IReadOnlyList<int> Paths) : UpgradePlan;

    public sealed record Invalid(string Reason) : UpgradePlan;
}

/// <summary>
/// Orders the purchases from the current Tiers to target Tiers: one Upgrade Path to its target
/// before the next, the path with the lowest target first (ties: top before middle before bottom),
/// so a crosspath is bought before the main path. No crosspath or price rules here (ADR 0006):
/// each step asks the game, and the Plan stops at the first refusal.
/// </summary>
public static class UpgradePlanner
{
    public static UpgradePlan Plan(string now, string target)
    {
        if (!TryParse(now, out var a)) return new UpgradePlan.Invalid($"\"{now}\" is not Tiers like 0-0-2");
        if (!TryParse(target, out var b)) return new UpgradePlan.Invalid($"\"{target}\" is not Tiers like 0-0-2");
        for (var p = 0; p < 3; p++)
            if (b[p] < a[p]) return new UpgradePlan.Invalid($"Tiers cannot go down ({now} to {target})");

        var order = Enumerable.Range(0, 3).Where(p => b[p] > a[p]).OrderBy(p => b[p]).ThenBy(p => p);
        var steps = new List<int>();
        foreach (var p in order)
            for (var t = a[p]; t < b[p]; t++) steps.Add(p);
        return new UpgradePlan.Steps(steps);
    }

    /// <summary>Parses "t-m-b" with each Tier 0 to 5.</summary>
    public static bool TryParse(string s, out int[] tiers)
    {
        tiers = new int[3];
        var parts = s.Split('-');
        if (parts.Length != 3) return false;
        for (var i = 0; i < 3; i++)
        {
            if (parts[i].Length != 1 || parts[i][0] < '0' || parts[i][0] > '5') return false;
            tiers[i] = parts[i][0] - '0';
        }
        return true;
    }

    public static string Format(int[] tiers) => $"{tiers[0]}-{tiers[1]}-{tiers[2]}";
}
