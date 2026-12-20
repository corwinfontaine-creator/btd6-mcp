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
    /// The game's tower placement mode: the press opens the placement ghost and only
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
/// <see cref="Unproven"/> is the one place that keeps a built capability switched off until a live
/// run proves it: delete its entry once research 07 records the proof.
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
        // Research 09 §3.1-3.3: placement mode, committed only by TryPlace.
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

    /// <summary>
    /// Built capabilities that stay degraded, in GameWorld and FakeWorld alike, until a live run
    /// proves them (research 09, live checks). Flip one on by deleting its entry here.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Unproven = new Dictionary<string, string>
    {
        [CapabilityNames.PrimeAbility(AbilityTargets.Position)] =
            "position Ability Targets committed by a click (SelectPointInput) are built but have not run live; research 09, live checks",
        [CapabilityOf("RepositionTowerInput")] =
            "position Ability Targets committed through the placement ghost (Darkshift, Mega Mine, Deploy) are built but have not run live; research 09, live checks",
        [CapabilityOf("DoorGunnerInput")] =
            "Tower Ability Targets committed on the press (Door Gunner) are built but have not run live; research 09, live checks",
        [CapabilityOf("RedeployInput")] =
            "tower-then-position Ability Targets (Redeploy) are built but have not run live; research 09, live checks",
    };

    /// <summary>The Ability Target an input class asks for: <see cref="AbilityTargets.None"/> for none, <see cref="AbilityTargets.Other"/> for an unknown one.</summary>
    public static string TargetOf(string? inputClass) =>
        string.IsNullOrEmpty(inputClass) ? AbilityTargets.None
        : Known.TryGetValue(inputClass, out var i) ? i.Target : AbilityTargets.Other;

    /// <summary>
    /// The capability a primed Ability with this input class needs: <c>prim.PrimeAbility.&lt;target&gt;</c>
    /// for a click, <c>prim.PrimeAbility.&lt;target&gt;_&lt;gesture&gt;</c> otherwise (Redeploy's
    /// gesture is its target's only one, so it is just <c>tower_then_position</c>). With no class,
    /// the target's own name.
    /// </summary>
    public static string CapabilityOf(string? inputClass, string? target = null)
    {
        if (inputClass != null && Known.TryGetValue(inputClass, out var i))
        {
            if (i.Gesture is null or AbilityGestures.Click || i.Target == AbilityTargets.TowerThenPosition)
                return CapabilityNames.PrimeAbility(i.Target);
            return CapabilityNames.PrimeAbility(i.Target + "_" + i.Gesture);
        }
        return CapabilityNames.PrimeAbility(target ?? AbilityTargets.Other);
    }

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
        var cap = CapabilityOf(inputClass, target);
        return caps.Entries.TryGetValue(cap, out var s) && !s.IsOk ? s.DegradedReason : null;
    }
}
