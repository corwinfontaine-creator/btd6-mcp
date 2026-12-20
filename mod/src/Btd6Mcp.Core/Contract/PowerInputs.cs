using System.Collections.Generic;

namespace Btd6Mcp.Core.Contract;

/// <summary>
/// How the game's own UI commits a primed Power (research 10 §2-3). Wire values: <c>use_power</c>
/// reports one as <c>input</c>, and each names a capability, <c>prim.PrimePower.&lt;class&gt;</c>
/// (<see cref="PowerInputs.CapabilityOf"/>).
/// </summary>
public static class PowerInputClasses
{
    /// <summary>
    /// Power mode with no position: the power branch of <c>InputManager.CursorUp</c>
    /// (<c>CheckPowerLocation</c>, then the game consumes and activates it at the cursor, which it
    /// does not use). Monkey Boost, Cash Drop, Dart Time.
    /// </summary>
    public const string Instant = "instant";

    /// <summary>
    /// Power mode at a point on the Track: the same <c>CursorUp</c> branch, where
    /// <c>TrackPower.CheckLocation</c> refuses any point off the Track. Road Spikes, Glue Trap, MOAB Mine.
    /// </summary>
    public const string Track = "track";

    /// <summary>
    /// A Power with a <c>TowerModel</c> (<c>PowerModel.tower</c>): the prime opens placement mode
    /// with it, and only <c>InputManager.TryPlace</c> commits it, at the Placement Ghost
    /// (<c>entityPositionWorld</c>), placing a new Tower. Energising Totem.
    /// </summary>
    public const string Placement = "placement";

    /// <summary>A Power the mod has not mapped: never driven.</summary>
    public const string Other = "other";
}

/// <summary>
/// The Powers the mod maps to the input class the game commits them with, from research 10 §3
/// (the seven owned Powers, from a static read of 58.2) and the game-data export it cites (the
/// rest, Medium). GameWorld checks the class against the game's own <c>PowerModel</c> when it
/// primes; FakeWorld believes the same table.
/// <para>
/// Each class has its own capability, <c>prim.PrimePower.&lt;class&gt;</c>. <see cref="Unproven"/>
/// keeps a built class switched off, in GameWorld and FakeWorld alike, until a live run proves it:
/// delete its entry once research 07 records the live pass of that class. Research 10's live run
/// (58.2) committed no Power through the old commit, so no class is proven yet.
/// </para>
/// </summary>
public static class PowerInputs
{
    /// <summary>
    /// Frames GameWorld waits, after <c>PrimePower</c>, for the game's <c>CheckPrimes</c> to enter
    /// power mode (research 10 §2.1) before it refuses the prime. A Plan waiting on a Power prime
    /// must wait longer than this, or a prime that does not take times out instead of being refused.
    /// </summary>
    public const int PrimeFrames = 60;

    /// <summary>
    /// Power id to its input class. Any other id is <see cref="PowerInputClasses.Other"/>. The server
    /// words its text from its own copy, <c>server/src/tools/powers.ts</c>: change both together.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Known = new Dictionary<string, string>
    {
        // Research 10 §3: PowerModel.tower null, not a TrackPower.
        ["MonkeyBoost"] = PowerInputClasses.Instant,
        ["CashDrop"] = PowerInputClasses.Instant,
        ["DartTime"] = PowerInputClasses.Instant,
        // From the export, not checked against 58.2 (not owned, so not in research 10 §3).
        ["Thrive"] = PowerInputClasses.Instant,
        ["SuperMonkeyStorm"] = PowerInputClasses.Instant,
        // Research 10 §3: Simulation.Powers.TrackPower (RoadSpikes, GlueTrap, MoabMine; CamoTrap from the export, not checked).
        ["RoadSpikes"] = PowerInputClasses.Track,
        ["GlueTrap"] = PowerInputClasses.Track,
        ["MoabMine"] = PowerInputClasses.Track,
        ["CamoTrap"] = PowerInputClasses.Track,
        // Research 10 §3: PowerModel.tower set (EnergisingTotem; the others from the export, not checked).
        ["EnergisingTotem"] = PowerInputClasses.Placement,
        ["BananaFarmer"] = PowerInputClasses.Placement,
        ["TechBot"] = PowerInputClasses.Placement,
        ["PortableLake"] = PowerInputClasses.Placement,
        ["Pontoon"] = PowerInputClasses.Placement,
    };

    /// <summary>Why a Power the mod has not mapped is not driven.</summary>
    public const string UnknownClass = "the game's input for this Power is not mapped";

    /// <summary>Why <c>prim.PrimePower.other</c> is degraded, in GameWorld and FakeWorld alike.</summary>
    public const string OtherUnmapped = "Powers the mod has not mapped to an input class (research 10 §3)";

    private const string NotLive = "built but has not run live; research 10, live checks";

    /// <summary>
    /// Built classes that stay degraded until a live run proves them, keyed by class. Research 10's
    /// live run refused every Power, so all three start here.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Unproven = new Dictionary<string, string>
    {
        [PowerInputClasses.Instant] = "a Power used with no position (power mode, CursorUp) is " + NotLive,
        [PowerInputClasses.Track] = "a Power put on the Track (power mode, CursorUp at a point) is " + NotLive,
        [PowerInputClasses.Placement] = "a Power placed like a Tower (placement mode, TryPlace at the ghost) is " + NotLive,
    };

    /// <summary>The input class of a Power id: <see cref="PowerInputClasses.Other"/> when unmapped.</summary>
    public static string ClassOf(string? powerId) =>
        powerId != null && Known.TryGetValue(powerId, out var c) ? c : PowerInputClasses.Other;

    /// <summary>The capability a Power of this class needs: <c>prim.PrimePower.&lt;class&gt;</c>.</summary>
    public static string CapabilityOf(string inputClass) => CapabilityNames.PrimePower(inputClass);

    /// <summary><see cref="Unproven"/> by capability name, as GameWorld and FakeWorld degrade them.</summary>
    public static IEnumerable<KeyValuePair<string, string>> UnprovenCapabilities()
    {
        foreach (var kv in Unproven) yield return new(CapabilityOf(kv.Key), kv.Value);
    }

    /// <summary>True when <paramref name="capability"/> is degraded only because its class has not run live yet.</summary>
    public static bool IsUnprovenOnly(string capability, Capabilities caps)
    {
        if (!caps.Entries.TryGetValue(capability, out var s) || s.IsOk) return false;
        foreach (var kv in UnprovenCapabilities())
            if (kv.Key == capability) return s.DegradedReason == kv.Value;
        return false;
    }

    /// <summary>True when the class takes a World Position (<c>at</c>).</summary>
    public static bool TakesPosition(string inputClass) =>
        inputClass is PowerInputClasses.Track or PowerInputClasses.Placement;
}
