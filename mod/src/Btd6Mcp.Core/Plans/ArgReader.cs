using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Core.Plans;

/// <summary>A schema error: a JSON pointer into the request body and what is wrong there.</summary>
public sealed record ArgError(string Pointer, string Message);

/// <summary>
/// Reads a Plan's <c>args</c> object, collecting every schema error with its JSON pointer
/// (<c>/args/at/x</c>) instead of stopping at the first. Game names are NOT checked here:
/// that needs live names, so it happens inside the Plan (unknown_name).
/// </summary>
public sealed class ArgReader
{
    private readonly JsonObject _args;
    private readonly string _base;
    public List<ArgError> Errors { get; }

    public ArgReader(JsonObject? args, string basePointer = "/args", List<ArgError>? errors = null)
    {
        _args = args ?? new JsonObject();
        _base = basePointer;
        Errors = errors ?? new List<ArgError>();
    }

    public bool Ok => Errors.Count == 0;

    public bool Has(string name) => _args.TryGetPropertyValue(name, out var v) && v is not null;

    private JsonNode? Get(string name) => _args.TryGetPropertyValue(name, out var v) ? v : null;

    private void Error(string name, string message) => Errors.Add(new ArgError($"{_base}/{name}", message));

    public string? String(string name, bool required = false)
    {
        var v = Get(name);
        if (v is null) { if (required) Error(name, "required"); return null; }
        if (v is JsonValue jv && jv.TryGetValue<string>(out var s) && s.Length > 0) return s;
        Error(name, "must be a non-empty string");
        return null;
    }

    public string? OneOf(string name, IReadOnlyCollection<string> allowed, string? fallback = null, bool required = false)
    {
        var s = String(name, required);
        if (s is null) return fallback;
        foreach (var a in allowed) if (a == s) return s;
        Error(name, "must be one of " + string.Join(", ", allowed));
        return fallback;
    }

    public int? Int(string name, bool required = false, int min = int.MinValue, int max = int.MaxValue)
    {
        var v = Get(name);
        if (v is null) { if (required) Error(name, "required"); return null; }
        if (v is JsonValue jv && jv.TryGetValue<double>(out var d) && d == System.Math.Floor(d) && d >= min && d <= max)
            return (int)d;
        Error(name, min == int.MinValue ? "must be an integer" : $"must be an integer from {min} to {max}");
        return null;
    }

    public double? Number(string name, bool required = false, double min = double.MinValue, double max = double.MaxValue)
    {
        var v = Get(name);
        if (v is null) { if (required) Error(name, "required"); return null; }
        if (v is JsonValue jv && jv.TryGetValue<double>(out var d) && d >= min && d <= max) return d;
        Error(name, "must be a number");
        return null;
    }

    public bool? Bool(string name, bool required = false)
    {
        var v = Get(name);
        if (v is null) { if (required) Error(name, "required"); return null; }
        if (v is JsonValue jv && jv.TryGetValue<bool>(out var b)) return b;
        Error(name, "must be true or false");
        return null;
    }

    /// <summary>A World Position <c>{x, y}</c>.</summary>
    public WorldPosition? Position(string name, bool required = false)
    {
        var v = Get(name);
        if (v is null) { if (required) Error(name, "required"); return null; }
        if (v is not JsonObject o) { Error(name, "must be an object {x, y}"); return null; }
        var inner = new ArgReader(o, $"{_base}/{name}", Errors);
        var x = inner.Number("x", required: true);
        var y = inner.Number("y", required: true);
        return x is null || y is null ? null : new WorldPosition(x.Value, y.Value);
    }

    public ArgReader? Object(string name, bool required = false)
    {
        var v = Get(name);
        if (v is null) { if (required) Error(name, "required"); return null; }
        if (v is JsonObject o) return new ArgReader(o, $"{_base}/{name}", Errors);
        Error(name, "must be an object");
        return null;
    }

    /// <summary>Report a custom error on a field.</summary>
    public void Invalid(string name, string message) => Error(name, message);

    public static JsonArray ToJson(IEnumerable<ArgError> errors)
    {
        var arr = new JsonArray();
        foreach (var e in errors) arr.Add(new JsonObject { ["pointer"] = e.Pointer, ["message"] = e.Message });
        return arr;
    }
}
