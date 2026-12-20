using System.Collections.Generic;

namespace Btd6Mcp.Core.Contract;

/// <summary>
/// How the player's pick of an Ability Target reaches the game: which cursor event of the game's
/// own targeting input commits it (research 09 §3). Not a wire value on its own: it names the
/// capability a primed Ability needs (<see cref="AbilityInputs.CapabilityOf"/>).
/// </summary>
public static class AbilityGestures
{
    /// <summary>One click, committed when it is released (<c>CursorUp</c>): Overclock, Blood Sacrifice, SelectPointInput.</summary>
    public const string Click = "click";

    /// <summary>One press on a Tower, committed on <c>CursorDown</c> with no release step: Door Gunner.</summary>
    public const string Press = "press";

    /// <summary>
    /// The game's tower placement mode: the press opens the Placement Ghost and only
    /// <c>InputManager.TryPlace</c> commits it (Darkshift, Deploy, PlaceProjectileAt, sub-tower deploys).
    /// </summary>
    public const string Place = "place";

    /// <summary>A press on a Tower, a pointer move that opens placement mode, then <c>TryPlace</c> at the drop point: Redeploy.</summary>
    public const string PressThenPlace = "press_then_place";
}

/// <summary>What the mod knows about one of the game's targeting input classes.</summary>
/// <param name="Target">Its Ability Target (<see cref="AbilityTargets"/>).</param>
/// <param name="Gesture">How the pick is committed (<see cref="AbilityGestures"/>); null for <see cref="AbilityTargets.Other"/>.</param>
/// <param name="WhyNot">For <see cref="AbilityTargets.Other"/>: why <c>use_ability</c> cannot drive it on the Player Path.</param>
public sealed record AbilityInput(string Target, string? Gesture, string? WhyNot = null);

/// <summary>
/// The game's targeting input classes (<c>GetCustomInputClass(true)</c> literals of the 58.2
/// interop) and what each needs, from research 09 (static read) and research 07 (live). Shared by
/// GameWorld, which commits each the way its class does, and FakeWorld, which believes the same.
/// <para>
/// Each mapped class has its own capability, <c>prim.PrimeAbility.&lt;InputClass&gt;</c>
/// (<see cref="CapabilityOf"/>): classes that share a gesture still have their own checks and
/// read-back, so a live run proves a class, not a gesture. <see cref="Unproven"/> is the one place
/// that keeps a built class switched off until a live run proves it: delete the entry of each class
/// research 07 records as proven.
/// </para>
/// </summary>
public static class AbilityInputs
{
    /// <summary>The classes the mod maps. Any other class is <see cref="AbilityTargets.Other"/>.</summary>
    public static readonly IReadOnlyDictionary<string, AbilityInput> Known = new Dictionary<string, AbilityInput>
    {
        // Live (58.2, research 07): one CursorUp on a Tower in validTowerIds.
        ["OverclockInput"] = new(AbilityTargets.Tower, AbilityGestures.Click),
        // Research 09 §3.9: the same CursorUp shape as OverclockInput (static read).
        ["BloodSacrificeInput"] = new(AbilityTargets.Tower, AbilityGestures.Click),
        ["TechBotInput"] = new(AbilityTargets.Tower, AbilityGestures.Click),
        ["TechBotUnlinkInput"] = new(AbilityTargets.Tower, AbilityGestures.Click),
        // Research 09 §3.7: commits on one CursorDown on a Tower in validTowerIds; no CursorUp.
        ["DoorGunnerInput"] = new(AbilityTargets.Tower, AbilityGestures.Press),
        // Research 09 §3.4: IsPositionValid, then OnValidPositionCursorUp commits.
        ["SelectPointInput"] = new(AbilityTargets.Position, AbilityGestures.Click),
        // Research 09 §3.1-3.3: the Placement Ghost, committed only by TryPlace.
        ["RepositionTowerInput"] = new(AbilityTargets.Position, AbilityGestures.Place),
        ["DeployInput"] = new(AbilityTargets.Position, AbilityGestures.Place),
        ["SubTowerDeployInput"] = new(AbilityTargets.Position, AbilityGestures.Place),
        // Research 09 §3.6: CursorDown on a Tower, a move past distToInitiatePlacement, then TryPlace.
        ["RedeployInput"] = new(AbilityTargets.TowerThenPosition, AbilityGestures.PressThenPlace),
        // Research 09 §3.5: the Ability's own button does not open it.
        ["AmbushTechInput"] = new(AbilityTargets.Other, null,
            "Ambush Tech's area is opened by the Tech Bot's own tower-menu button (AmbushTech.PerformCustomUIAction), not by pressing the Ability, and no Plan presses that button yet"),
        // Research 09 §3.8: Targeting, not an Ability Target; the press itself fires Carpet Bomb.
        ["ParagonCarpetBombSelectMultiPoint"] = new(AbilityTargets.Other, null,
            "Carpet Bomb's points are set through the Ace Paragon's Targeting button, not when the Ability is used; pressing it fires along the points already set"),
        ["SelectMultiPointInput"] = new(AbilityTargets.Other, null,
            "SelectMultiPointInput is a Targeting input (points set through a Tower's Targeting button), never an Ability's"),
    };

    /// <summary>Why an unmapped or unreadable input class is not driven.</summary>
    public const string UnknownClass = "the game's targeting input for this Ability is not mapped";

    private const string NotLive = "built but has not run live; research 09, live checks";

    /// <summary>
    /// Built input classes that stay degraded, in GameWorld and FakeWorld alike, until a live run
    /// proves them, keyed by class. Flip one on by deleting its entry once research 07 records the
    /// live pass of that class.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Unproven = new Dictionary<string, string>
    {
        ["BloodSacrificeInput"] = "Blood Sacrifice's Tower target (BloodSacrificeInput) is " + NotLive,
        ["TechBotInput"] = "the Tech Bot's link (TechBotInput) is " + NotLive,
        ["TechBotUnlinkInput"] = "the Tech Bot's unlink (TechBotUnlinkInput) is " + NotLive,
        ["DoorGunnerInput"] = "Door Gunner's Tower target, committed on the press (DoorGunnerInput), is " + NotLive,
        ["SelectPointInput"] = "a position committed by a click (SelectPointInput) is " + NotLive,
        ["RepositionTowerInput"] = "Darkshift's position, committed through the Placement Ghost (RepositionTowerInput), is " + NotLive,
        ["DeployInput"] = "a position committed through the Placement Ghost (DeployInput) is " + NotLive,
        ["SubTowerDeployInput"] = "a sub-tower deploy through the Placement Ghost (SubTowerDeployInput) is " + NotLive,
        ["RedeployInput"] = "Redeploy's Tower then position (RedeployInput) is " + NotLive,
    };

    /// <summary><see cref="Unproven"/> by capability name, as GameWorld and FakeWorld degrade them.</summary>
    public static IEnumerable<KeyValuePair<string, string>> UnprovenCapabilities()
    {
        foreach (var kv in Unproven) yield return new(CapabilityOf(kv.Key), kv.Value);
    }

    /// <summary>
    /// True when <paramref name="capability"/> is degraded only because its input class has not run
    /// live yet (nothing is broken), not because the game build lacks what it needs.
    /// </summary>
    public static bool IsUnprovenOnly(string capability, Capabilities caps)
    {
        if (!caps.Entries.TryGetValue(capability, out var s) || s.IsOk) return false;
        foreach (var kv in UnprovenCapabilities())
            if (kv.Key == capability) return s.DegradedReason == kv.Value;
        return false;
    }

    /// <summary>The Ability Target an input class asks for: <see cref="AbilityTargets.None"/> for none, <see cref="AbilityTargets.Other"/> for an unknown one.</summary>
    public static string TargetOf(string? inputClass) =>
        string.IsNullOrEmpty(inputClass) ? AbilityTargets.None
        : Known.TryGetValue(inputClass, out var i) ? i.Target : AbilityTargets.Other;

    /// <summary>
    /// The capability a primed Ability with this input class needs: <c>prim.PrimeAbility.&lt;InputClass&gt;</c>
    /// for a mapped class, <c>prim.PrimeAbility.other</c> (always degraded) for any other.
    /// </summary>
    public static string CapabilityOf(string? inputClass) =>
        inputClass != null && Known.TryGetValue(inputClass, out var i) && i.Target != AbilityTargets.Other
            ? CapabilityNames.PrimeAbility(inputClass)
            : CapabilityNames.PrimeAbility(AbilityTargets.Other);

    /// <summary>
    /// Why <c>use_ability</c> cannot drive an Ability with this input class in this game build, or
    /// null when it can: the class's own reason when it is <see cref="AbilityTargets.Other"/>, else
    /// its capability's degraded reason.
    /// </summary>
    public static string? WhyUnsupported(string? inputClass, string target, Capabilities caps)
    {
        if (target == AbilityTargets.None) return null;
        if (target == AbilityTargets.Other)
            return inputClass != null && Known.TryGetValue(inputClass, out var i) && i.WhyNot != null ? i.WhyNot : UnknownClass;
        var cap = CapabilityOf(inputClass);
        return caps.Entries.TryGetValue(cap, out var s) && !s.IsOk ? s.DegradedReason : null;
    }
}
