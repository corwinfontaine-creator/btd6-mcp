using System.Collections.Generic;

namespace Btd6Mcp.Core.Contract;

/// <summary>A point in the game's own board coordinates, origin at the centre (World Position).</summary>
public sealed record WorldPosition(double X, double Y);

/// <summary>
/// The compact board attached to every in-Match envelope (the <c>board</c> lens, design §2.2).
/// </summary>
/// <param name="Round">The current or next Round, numbered from 1 as the player sees it. The game is 0-based: add 1.</param>
/// <param name="LastRound">The Round that wins the Match, from 1 (Easy: 40). The game's <c>GetEndRound()</c> + 1.</param>
/// <param name="Speed">One of <see cref="Speeds"/>.</param>
/// <param name="Hero">The Hero, without its Hero Panel; null when none is placed.</param>
public sealed record BoardView(
    double Cash,
    int Lives,
    int Round,
    int LastRound,
    string Speed,
    bool AutoStart,
    IReadOnlyList<TowerView> Towers,
    HeroView? Hero = null);

/// <summary>One Tower on the board.</summary>
/// <param name="Id">The Tower Id, never reused within a Match.</param>
/// <param name="Type">The Tower Type id, for example "DartMonkey".</param>
/// <param name="Tiers">Top-middle-bottom, as in "2-0-4". Always "0-0-0" for the Hero, which has a Hero Level instead.</param>
/// <param name="At">Its World Position (the simulation's own 2D position, not Unity's 3D one).</param>
/// <param name="Next">Price of the next Tier per Upgrade Path (top, middle, bottom); null where none can be bought, and all null for the Hero.</param>
/// <param name="Sell">What selling it would refund now.</param>
/// <param name="AbilitiesReady">Ids of Abilities ready to use.</param>
/// <param name="ParagonDegree">Set only for a Paragon.</param>
/// <param name="Level">The Hero Level; set only for the Hero.</param>
public sealed record TowerView(
    int Id,
    string Type,
    string Tiers,
    WorldPosition At,
    string Targeting,
    IReadOnlyList<double?> Next,
    double Sell,
    IReadOnlyList<string> AbilitiesReady,
    int? ParagonDegree = null,
    int? Level = null);

/// <summary>Values of <see cref="BoardView.Speed"/>.</summary>
public static class Speeds
{
    public const string Normal = "normal";
    public const string Fast = "fast";
}
