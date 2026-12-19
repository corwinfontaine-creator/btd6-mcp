using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Btd6Mcp.Core.Contract;

/// <summary>
/// Which lenses and primitives work in this game build, from <c>IGameWorld.Probe</c> (design §1.1).
/// Keys: "lens.&lt;name&gt;" and "prim.&lt;Primitive&gt;[.&lt;variant&gt;]".
/// </summary>
public sealed record Capabilities(IReadOnlyDictionary<string, CapabilityStatus> Entries)
{
    /// <summary>True unless the capability is listed as degraded. An unlisted capability counts as ok.</summary>
    public bool IsOk(string capability) =>
        !Entries.TryGetValue(capability, out var s) || s.IsOk;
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
