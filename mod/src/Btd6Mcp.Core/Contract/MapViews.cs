using System.Collections.Generic;

namespace Btd6Mcp.Core.Contract;

/// <summary>Whether a Tower Type can stand at a World Position (the <c>placement(type, pos)</c> lens).</summary>
/// <param name="Reason">When it cannot: one of <see cref="RejectionReasons"/>.</param>
public sealed record PlacementView(string Type, WorldPosition At, bool CanPlace, double? Cost, string? Reason = null);

/// <summary>The Map's Placement Areas and Track (the <c>map</c> lens), all in World Positions.</summary>
public sealed record MapView(string Id, string Name, IReadOnlyList<PlacementAreaView> Areas, IReadOnlyList<TrackView> Tracks);

/// <summary>One Placement Area as a polygon.</summary>
/// <param name="Kind">One of <see cref="AreaKinds"/>.</param>
public sealed record PlacementAreaView(string Kind, IReadOnlyList<WorldPosition> Polygon);

/// <summary>One path bloons follow, as a polyline.</summary>
public sealed record TrackView(IReadOnlyList<WorldPosition> Points);

/// <summary>Values of <see cref="PlacementAreaView.Kind"/>.</summary>
public static class AreaKinds
{
    public const string Land = "land";
    public const string Water = "water";
    public const string Track = "track";
    public const string Blocked = "blocked";
}

/// <summary>Live names of one kind, for NameResolver (the <c>names(kind)</c> lens).</summary>
public sealed record NamesView(string Kind, IReadOnlyList<NameEntry> Entries);

/// <summary>
/// Values of <see cref="LensSet.NamesKind"/> (and <see cref="NamesView.Kind"/>): the kinds Core's Plans
/// ask for. <c>save</c> lists saved Matches (id = Map id, display = "round N"); the Purchase kinds
/// (<c>monkey_knowledge</c>, <c>hero</c>, <c>tower_type</c>, <c>upgrade</c>, <c>power</c>,
/// <c>insta_pack</c>) are the <see cref="Helpers.UiPaths.Shop"/> NamesKind values.
/// </summary>
public static class NameKinds
{
    public const string TowerType = "tower_type";
    public const string Hero = "hero";
    public const string Map = "map";
    public const string Difficulty = "difficulty";
    public const string Mode = "mode";
    public const string Power = "power";
    public const string Save = "save";
    public const string MonkeyKnowledge = "monkey_knowledge";
    public const string Upgrade = "upgrade";
    public const string InstaPack = "insta_pack";
}

/// <summary>A game id and its display name.</summary>
public sealed record NameEntry(string Id, string Display);

/// <summary>The active Screen's buttons (the <c>ui(path?)</c> lens).</summary>
public sealed record UiView(string? Path, IReadOnlyList<UiButton> Buttons);

/// <summary>One button: its GameObject path, its label and whether it can be pressed.</summary>
public sealed record UiButton(string Path, string? Text, bool Interactable);
