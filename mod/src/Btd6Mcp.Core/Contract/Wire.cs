using System.Text.Json;
using System.Text.Json.Serialization;

namespace Btd6Mcp.Core.Contract;

/// <summary>
/// The one set of JSON options for everything on the wire: camelCase property names, enums as
/// camelCase strings, nulls omitted (so an absent field and a null one mean the same; TS parses
/// both as nullish).
/// </summary>
public static class Wire
{
    public static readonly JsonSerializerOptions Options = Create();

    private static JsonSerializerOptions Create()
    {
        var o = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DictionaryKeyPolicy = null, // receipt ids and capability names go out as-is
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = false,
        };
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return o;
    }

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
}
