using System.Collections.Generic;

namespace Btd6Mcp.Core.Contract;

/// <summary>The Hero in the Match (the <c>hero</c> lens, and <c>board.hero</c>).</summary>
/// <param name="Type">The Hero's Tower Type id, for example "Quincy".</param>
/// <param name="TowerId">The Hero's Tower Id once placed; null before.</param>
/// <param name="Level">Hero Level, 1 to 20.</param>
/// <param name="LevelUpPrice">Cash to buy the next Hero Level; null at 20.</param>
/// <param name="Panel">The Hero Panel controls; empty for a Hero with none. Null in <c>board.hero</c>.</param>
public sealed record HeroView(
    string Type,
    int? TowerId,
    int Level,
    double? LevelUpPrice = null,
    IReadOnlyList<HeroPanelControl>? Panel = null);

/// <summary>One Hero Panel control (a Geraldo shop item, a Corvus spell, a Rosalia mode, a button).</summary>
/// <param name="Kind">One of <see cref="HeroPanelKinds"/>.</param>
public sealed record HeroPanelControl(
    string Id,
    string Kind,
    string Label,
    bool Available,
    double? Price = null,
    string? Reason = null);

/// <summary>Values of <see cref="HeroPanelControl.Kind"/>.</summary>
public static class HeroPanelKinds
{
    public const string Button = "button";
    public const string ShopItem = "shop_item";
    public const string Spell = "spell";
    public const string Mode = "mode";
}
