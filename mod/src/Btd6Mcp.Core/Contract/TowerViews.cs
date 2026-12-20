using System.Collections.Generic;

namespace Btd6Mcp.Core.Contract;

/// <summary>A placeable Tower Type or Hero (the <c>tower_types</c> lens).</summary>
/// <param name="Id">The game's id, for example "DartMonkey"; used as the API key.</param>
/// <param name="Name">The display name, for example "Dart Monkey".</param>
/// <param name="Kind">One of <see cref="TowerTypeKinds"/>.</param>
/// <param name="Cost">Base cost at the current Difficulty; null outside a Match.</param>
/// <param name="Locked">Not yet an Unlock in the Profile.</param>
public sealed record TowerTypeView(string Id, string Name, string Kind, double? Cost, bool Locked);

/// <summary>One Tower in detail (the <c>tower(id)</c> lens).</summary>
/// <param name="Tiers">Top-middle-bottom; always "0-0-0" for the Hero.</param>
/// <param name="Paths">Exactly three: top, middle, bottom. None for the Hero, which has no Upgrade Paths.</param>
/// <param name="CanTargetPoint">The Tower takes a target point (Mortar, Dartling, ...).</param>
/// <param name="Level">The Hero Level; set only for the Hero.</param>
public sealed record TowerDetailView(
    int Id,
    string Type,
    string Tiers,
    WorldPosition At,
    string Targeting,
    IReadOnlyList<string> TargetingOptions,
    IReadOnlyList<UpgradePathView> Paths,
    IReadOnlyList<AbilityView> Abilities,
    double Sell,
    bool CanTargetPoint = false,
    ParagonView? Paragon = null,
    int? Level = null);

/// <summary>One Upgrade Path of a Tower: its Tier and whether the next Tier can be bought now.</summary>
/// <param name="Path">0 = top, 1 = middle, 2 = bottom.</param>
/// <param name="Reason">When not allowed: one of <see cref="RejectionReasons"/>.</param>
/// <param name="HeldBy">With <see cref="RejectionReasons.Tier5Taken"/>: the Tower Id of the Tower that holds that Tier 5.</param>
public sealed record UpgradePathView(
    int Path,
    int Tier,
    string? NextName,
    double? NextPrice,
    bool Allowed,
    string? Reason = null,
    int? HeldBy = null);

/// <summary>An Ability a Tower has.</summary>
/// <param name="Target">Its Ability Target: one of <see cref="AbilityTargets"/>.</param>
/// <param name="ValidTargets">With <see cref="AbilityTargets.Tower"/> or <see cref="AbilityTargets.TowerThenPosition"/>:
/// the Tower Ids the game shows as valid targets, when the game exposed them; null otherwise.</param>
/// <param name="InputMode">The game's own name for the targeting input mode (for example "OverclockInput"); null
/// for an Ability with no Ability Target. Diagnostic: it names what is not mapped yet.</param>
/// <param name="Unsupported">Why <c>use_ability</c> cannot use it in this game build (an Ability Target not mapped,
/// or built but not yet proven live: <see cref="AbilityInputs.WhyUnsupported"/>); null when it can.</param>
public sealed record AbilityView(string Id, string Name, bool Ready, double CooldownRemainingSec,
    string Target = AbilityTargets.None,
    IReadOnlyList<int>? ValidTargets = null,
    string? InputMode = null,
    string? Unsupported = null);

/// <summary>Values of <see cref="AbilityView.Target"/>: what the player picks after pressing the Ability.</summary>
public static class AbilityTargets
{
    /// <summary>Nothing: the press fires it (Carpet Bomb too: its points are set beforehand through Targeting).</summary>
    public const string None = "none";

    /// <summary>A Tower (Overclock, Ultraboost, Blood Sacrifice, Door Gunner): <c>onTower</c>.</summary>
    public const string Tower = "tower";

    /// <summary>A World Position (Darkshift; Mega Mine and Spirit Walk are not yet confirmed, research 09): <c>at</c>.</summary>
    public const string Position = "position";

    /// <summary>A Tower, then a World Position to move it to (Redeploy): <c>onTower</c> and <c>at</c>.</summary>
    public const string TowerThenPosition = "tower_then_position";

    /// <summary>An input the mod cannot drive through the Ability's own press, or one not mapped (<see cref="AbilityInputs"/>).</summary>
    public const string Other = "other";

    /// <summary>Why <c>prim.PrimeAbility.other</c> is degraded, in GameWorld and FakeWorld alike.</summary>
    public const string OtherUnmapped =
        "Ability Targets use_ability cannot drive (AmbushTechInput, SelectMultiPointInput, ParagonCarpetBombSelectMultiPoint: set through Targeting or a tower-menu button, not the Ability press; research 09) and unknown input classes";
}

/// <summary>Paragon facts: the price to make one now, or the Paragon Degree once it is one.</summary>
public sealed record ParagonView(bool Available, double? Price, int? Degree, string? Reason = null);

/// <summary>Values of <see cref="TowerTypeView.Kind"/>.</summary>
public static class TowerTypeKinds
{
    public const string Tower = "tower";
    public const string Hero = "hero";
}
