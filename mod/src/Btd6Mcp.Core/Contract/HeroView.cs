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

/// <summary>Hero Tower Type ids the Hero Panel depends on.</summary>
public static class HeroTypes
{
    /// <summary>The only Hero with a shop; the game holds a shop stock for every player whatever the Hero.</summary>
    public const string Geraldo = "Geraldo";
}

/// <summary>Values of <see cref="HeroPanelControl.Kind"/>.</summary>
public static class HeroPanelKinds
{
    public const string Button = "button";
    public const string ShopItem = "shop_item";
    public const string Spell = "spell";
    public const string Mode = "mode";
}

/// <summary>
/// The shape of <see cref="HeroPanelControl.Id"/>, as the <c>hero</c> lens builds it:
/// <c>level_up</c>, <c>spell:&lt;CorvusSpellType&gt;</c>, <c>shop:&lt;Geraldo item name&gt;</c>,
/// <c>ui:&lt;selection-menu button id&gt;</c>.
/// </summary>
public static class HeroPanelIds
{
    public const string LevelUp = "level_up";
    public const string SpellPrefix = "spell:";
    public const string ShopPrefix = "shop:";
    public const string UiPrefix = "ui:";

    /// <summary>The control id of a Geraldo shop item.</summary>
    public static string ShopItem(string itemName) => ShopPrefix + itemName;

    /// <summary>
    /// The bare Geraldo item name of a shop control id (what the game's
    /// <c>GetGeraldoItemWithName</c> takes); the id itself when it has no shop prefix.
    /// </summary>
    public static string ItemOf(string controlId) =>
        controlId.StartsWith(ShopPrefix, System.StringComparison.Ordinal) ? controlId.Substring(ShopPrefix.Length) : controlId;
}
