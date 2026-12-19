using System;
using System.Collections.Generic;
using System.Linq;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Core.Helpers;

/// <summary>
/// Candidate spots near a refused placement: rings 4 units apart out to 40 units, about 4 units
/// between points on a ring, nearest first, clipped to the board. The caller probes them with
/// the game's own placement check, at most <see cref="ProbesPerFrame"/> per frame.
/// </summary>
public static class PlacementAdvisor
{
    public const double Step = 4;
    public const double MaxRadius = 40;
    public const int ProbesPerFrame = 200;

    /// <summary>
    /// The board's World Position extent. PLACEHOLDER pinned by live conformance: the playable
    /// area is about this size around the origin; candidates outside it are not probed.
    /// </summary>
    public const double HalfWidth = 160, HalfHeight = 120;

    public static IEnumerable<WorldPosition> Candidates(WorldPosition from)
    {
        var list = new List<(WorldPosition P, double D, int Order)>();
        var order = 0;
        for (var r = Step; r <= MaxRadius + 1e-9; r += Step)
        {
            var n = Math.Max(8, (int)Math.Round(2 * Math.PI * r / Step));
            for (var i = 0; i < n; i++)
            {
                var a = 2 * Math.PI * i / n;
                var x = Math.Round(from.X + r * Math.Cos(a), 1);
                var y = Math.Round(from.Y + r * Math.Sin(a), 1);
                if (Math.Abs(x) > HalfWidth || Math.Abs(y) > HalfHeight) continue;
                list.Add((new WorldPosition(x, y), r, order++));
            }
        }
        return list.OrderBy(c => c.D).ThenBy(c => c.Order).Select(c => c.P);
    }
}
