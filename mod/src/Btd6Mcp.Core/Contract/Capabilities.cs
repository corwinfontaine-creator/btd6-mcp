using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Btd6Mcp.Core.Contract;

/// <summary>
/// Which lenses and primitives work in this game build, from <c>IGameWorld.Probe</c> (design §1.1).
/// Keys: "lens.&lt;name&gt;[.&lt;field&gt;]" and "prim.&lt;Primitive&gt;[.&lt;variant&gt;]".
/// </summary>
public sealed record Capabilities(IReadOnlyDictionary<string, CapabilityStatus> Entries)
{
    /// <summary>True unless the capability is listed as degraded. An unlisted capability counts as ok.</summary>
    public bool IsOk(string capability) =>
        !Entries.TryGetValue(capability, out var s) || s.IsOk;
}

/// <summary>
/// Capability names that depend on a Plan's arguments: one per menu Screen a Plan may open, and one
/// per set of UI paths a Plan presses (UiPaths). GameWorld reports one degraded when its menu name or
/// button paths are not pinned from a primary source, so the Plan answers <c>unsupported</c> instead
/// of touching the game (research 07, "Menu names").
/// </summary>
public static class CapabilityNames
{
    /// <summary>A primitive, optionally one variant of it: <c>prim.&lt;primitive&gt;[.&lt;variant&gt;]</c>.</summary>
    public static string Prim(string primitive, string? variant = null) =>
        variant == null ? "prim." + primitive : "prim." + primitive + "." + variant;

    /// <summary>Opening the menu of one Screen by its menu name: <c>prim.OpenMenu.&lt;screen&gt;</c>.</summary>
    public static string OpenMenu(string screen) => "prim.OpenMenu." + screen;

    /// <summary>Priming one kind of item in the game's input mode: <c>prim.Prime.&lt;kind&gt;</c> (<see cref="PrimeKinds"/>).</summary>
    public static string Prime(string kind) => "prim.Prime." + kind;

    /// <summary>
    /// Pressing an Ability that needs this Ability Target and committing it through the game's own
    /// targeting mode: <c>prim.PrimeAbility.&lt;target&gt;</c> (<see cref="AbilityTargets"/>).
    /// </summary>
    public static string PrimeAbility(string target) => "prim.PrimeAbility." + target;

    /// <summary>
    /// Using a Power of one input class through the game's own power or placement mode:
    /// <c>prim.PrimePower.&lt;class&gt;</c> (<see cref="PowerInputClasses"/>).
    /// </summary>
    public static string PrimePower(string inputClass) => "prim.PrimePower." + inputClass;

    /// <summary>A shop's item and buy-button paths for one Purchase kind: <c>prim.PressButton.shop_&lt;kind&gt;</c>.</summary>
    public static string Shop(string kind) => "prim.PressButton.shop_" + kind;

    /// <summary>
    /// The profile lens's Selected Hero (<c>ProfileModel.primaryHero</c>), probed apart from the lens so
    /// that losing it costs only <c>selectedHero</c> (and <c>choose_hero</c>'s stronger proof), not the Profile.
    /// </summary>
    public const string SelectedHero = "lens.profile.selected_hero";

    /// <summary>The hero select Screen's Hero tiles and select button.</summary>
    public const string HeroSelect = "prim.PressButton.hero_select";

    /// <summary>The hero select Screen's skin buttons.</summary>
    public const string HeroSkin = "prim.PressButton.hero_skin";

    /// <summary>The defeat Screen's Monkey Money continue button.</summary>
    public const string DefeatContinue = "prim.PressButton.defeat_continue";

    /// <summary>The Profile level-up overlay's pages with no Button, answered by their own click handlers.</summary>
    public const string LevelUpPages = "prim.PressButton.level_up_pages";
}

/// <summary>A capability's state: <c>"ok"</c>, or <c>{"degraded": "&lt;reason&gt;"}</c> on the wire.</summary>
[JsonConverter(typeof(CapabilityStatusConverter))]
public sealed record CapabilityStatus(string? DegradedReason)
{
    public static readonly CapabilityStatus Ok = new((string?)null);
    public static CapabilityStatus Degraded(string reason) => new(reason);
    public bool IsOk => DegradedReason is null;
}

/// <summary>Reads and writes <see cref="CapabilityStatus"/> in its wire shape.</summary>
public sealed class CapabilityStatusConverter : JsonConverter<CapabilityStatus>
{
    public override CapabilityStatus Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            var s = reader.GetString();
            if (s == "ok") return CapabilityStatus.Ok;
            throw new JsonException($"Unknown capability status \"{s}\".");
        }
        using var doc = JsonDocument.ParseValue(ref reader);
        if (doc.RootElement.ValueKind == JsonValueKind.Object
            && doc.RootElement.TryGetProperty("degraded", out var reason))
            return CapabilityStatus.Degraded(reason.GetString() ?? "");
        throw new JsonException("A capability status is \"ok\" or {\"degraded\": reason}.");
    }

    public override void Write(Utf8JsonWriter writer, CapabilityStatus value, JsonSerializerOptions options)
    {
        if (value.IsOk) { writer.WriteStringValue("ok"); return; }
        writer.WriteStartObject();
        writer.WriteString("degraded", value.DegradedReason);
        writer.WriteEndObject();
    }
}
