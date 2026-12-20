using System.Collections.Generic;

namespace Btd6Mcp.Core.Contract;

/// <summary>Owned Powers and Insta Monkeys (the <c>inventory</c> lens).</summary>
public sealed record InventoryView(IReadOnlyList<OwnedPower> Powers, IReadOnlyList<OwnedInsta> InstaMonkeys);

/// <summary>A Power owned in the Profile.</summary>
public sealed record OwnedPower(string Id, int Count);

/// <summary>Insta Monkeys of one Tower Type at one set of Tiers.</summary>
public sealed record OwnedInsta(string TowerType, string Tiers, int Count);

/// <summary>The Profile, read only (the <c>profile</c> lens). Nothing writes it (ADR 0004).</summary>
/// <param name="SelectedHero">
/// The Selected Hero's tower id (<c>ProfileModel.primaryHero</c>, for example "Quincy"); null when the
/// game has none or it cannot be read.
/// </param>
public sealed record ProfileView(
    double MonkeyMoney,
    int KnowledgePoints,
    long? Xp,
    IReadOnlyList<string> OwnedKnowledge,
    IReadOnlyList<string> UnlockedTowers,
    IReadOnlyList<string> UnlockedHeroes,
    bool AccountFlagged,
    string? SelectedHero = null);
