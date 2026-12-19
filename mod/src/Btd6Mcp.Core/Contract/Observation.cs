using System.Collections.Generic;

namespace Btd6Mcp.Core.Contract;

/// <summary>Lens names (design §1.1). Wire values for <c>observe.lenses</c>.</summary>
public static class Lenses
{
    public const string Screen = "screen";
    public const string Match = "match";
    public const string Board = "board";
    public const string Tower = "tower";
    public const string TowerTypes = "tower_types";
    public const string Placement = "placement";
    public const string Map = "map";
    public const string Hero = "hero";
    public const string Inventory = "inventory";
    public const string Profile = "profile";
    public const string Names = "names";
    public const string Ui = "ui";

    public static readonly IReadOnlyList<string> All = new[]
    {
        Screen, Match, Board, Tower, TowerTypes, Placement, Map, Hero, Inventory, Profile, Names, Ui,
    };

    /// <summary>
    /// Lenses that describe a Match and mean nothing elsewhere: <c>observe</c> answers wrong_screen
    /// for them unless the Screen is in_match, victory or defeat.
    /// </summary>
    public static readonly IReadOnlyList<string> InMatchOnly = new[] { Match, Board, Tower, Placement, Map, Hero };
}

/// <summary>Which lenses to read in one frame, with the arguments the parametrised ones need.</summary>
/// <param name="Lenses">Names from <see cref="Contract.Lenses"/>. <c>screen</c> is always read.</param>
/// <param name="Tower">Tower Id for the <c>tower</c> lens.</param>
/// <param name="Placement">Tower Type and World Position for the <c>placement</c> lens.</param>
/// <param name="NamesKind">For the <c>names</c> lens: "tower_type", "hero", "map", "power", ...</param>
/// <param name="UiPath">Root path for the <c>ui</c> lens.</param>
/// <param name="Receipts">Receipt ids whose current state the caller wants back.</param>
public sealed record LensSet(
    IReadOnlyList<string> Lenses,
    int? Tower = null,
    PlacementQuery? Placement = null,
    string? NamesKind = null,
    string? UiPath = null,
    IReadOnlyList<string>? Receipts = null);

/// <summary>Wire form <c>{type, x, y}</c> of <c>observe.args.placement</c>.</summary>
public sealed record PlacementQuery(string Type, double X, double Y);

/// <summary>
/// What one <c>IGameWorld.Observe</c> returned: plain DTOs, read on the main thread in one frame.
/// Lenses not asked for are null.
/// </summary>
public sealed record Observation(
    ScreenView Screen,
    MatchView? Match = null,
    BoardView? Board = null,
    TowerDetailView? Tower = null,
    IReadOnlyList<TowerTypeView>? TowerTypes = null,
    PlacementView? Placement = null,
    MapView? Map = null,
    HeroView? Hero = null,
    InventoryView? Inventory = null,
    ProfileView? Profile = null,
    NamesView? Names = null,
    UiView? Ui = null,
    IReadOnlyDictionary<string, Receipt>? Receipts = null);
