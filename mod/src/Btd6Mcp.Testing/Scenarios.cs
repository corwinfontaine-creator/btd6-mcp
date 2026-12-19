using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Testing;

/// <summary>
/// One hand-made scenario from <c>protocol/scenarios/*.json</c>: an initial world and a list of
/// steps. A step is a bridge call (<c>call</c> + <c>body</c>), a world change (<c>world</c>), or
/// frames passing (<c>frames</c>). Calls carry an <c>expect</c> (status and a subset of the
/// reply body), an optional exact <c>actuated</c> list of primitive names, and <c>save</c>
/// (variable name to JSON pointer) for later <c>"$name"</c> strings.
/// </summary>
public sealed record Scenario(string Name, string File, JsonObject Root)
{
    public JsonObject World => Root["world"] as JsonObject ?? new JsonObject();
    public JsonArray Steps => Root["steps"] as JsonArray ?? new JsonArray();
    public IReadOnlyList<string> Tags => (Root["tags"] as JsonArray)?.Select(t => (string)t!).ToList() ?? new List<string>();
}

/// <summary>Where a scenario runs: straight into the Dispatcher (CoreRig) or over HTTP (HostRig).</summary>
public interface IScenarioTarget
{
    /// <summary>True when the target can send raw HTTP (auth and path overrides).</summary>
    bool IsHttp { get; }

    Reply Call(string endpoint, string body, string? protocolHeader, string? auth, string? path);

    /// <summary>Runs <paramref name="action"/> on the world with no frame in progress.</summary>
    T WithWorld<T>(Func<FakeWorld, T> action);

    void StepFrames(int n);
}

public sealed class ScenarioFailure : Exception
{
    public ScenarioFailure(string message) : base(message) { }
}

public static class Scenarios
{
    /// <summary>The repo's <c>protocol/</c> directory, found by walking up from <paramref name="from"/>.</summary>
    public static string ProtocolDir(string? from = null)
    {
        var dir = new DirectoryInfo(from ?? AppContext.BaseDirectory);
        while (dir is not null)
        {
            var p = Path.Combine(dir.FullName, "protocol", "scenarios");
            if (Directory.Exists(p)) return Path.Combine(dir.FullName, "protocol");
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("protocol/scenarios not found above " + (from ?? AppContext.BaseDirectory));
    }

    public static Scenario Load(string file)
    {
        var root = JsonNode.Parse(File.ReadAllText(file), documentOptions: new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        }) as JsonObject ?? throw new ScenarioFailure($"{file}: not a JSON object");
        var name = (string?)root["name"] ?? Path.GetFileNameWithoutExtension(file);
        return new Scenario(name, file, root);
    }

    public static IReadOnlyList<Scenario> LoadAll(string? protocolDir = null) =>
        Directory.GetFiles(Path.Combine(protocolDir ?? ProtocolDir(), "scenarios"), "*.json")
            .OrderBy(f => f, StringComparer.Ordinal).Select(Load).ToList();

    /// <summary>Runs every step; throws <see cref="ScenarioFailure"/> at the first unmet expectation.</summary>
    public static void Run(Scenario s, IScenarioTarget target, Action<int, JsonObject, Reply>? onReply = null)
    {
        var vars = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        for (var i = 0; i < s.Steps.Count; i++)
        {
            var step = s.Steps[i] as JsonObject ?? throw new ScenarioFailure($"{s.Name} step {i}: not an object");
            var where = $"{s.Name} step {i}" + (step["note"] is { } note ? $" ({note})" : "");
            if (step["world"] is JsonObject op)
            {
                target.WithWorld(w => { w.Apply(op); return 0; });
                continue;
            }
            if (step["frames"] is { } frames)
            {
                target.StepFrames((int)frames);
                continue;
            }
            var call = (string?)step["call"] ?? throw new ScenarioFailure($"{where}: needs call, world or frames");
            if ((bool?)step["httpOnly"] == true && !target.IsHttp) continue;

            var body = Substitute(step["body"] ?? new JsonObject(), vars)!;
            var before = target.WithWorld(w => w.Actuated.Count);
            var reply = target.Call(call, body.ToJsonString(), step.ContainsKey("protocolHeader") ? (string?)step["protocolHeader"] : ProtocolInfo.Version,
                (string?)step["auth"], (string?)step["path"]);
            var actuated = target.WithWorld(w => w.Actuated.Skip(before).Select(p => p.GetType().Name).ToList());
            onReply?.Invoke(i, step, reply);

            if (step["expect"] is JsonObject expect)
            {
                if (expect["status"] is { } st && (int)st != reply.Status)
                    throw new ScenarioFailure($"{where}: expected HTTP {(int)st}, got {reply.Status}: {reply.Raw}");
                if (expect["body"] is { } eb)
                {
                    var problem = Match(Substitute(eb, vars), reply.Body, "");
                    if (problem is not null) throw new ScenarioFailure($"{where}: {problem}\n  reply: {reply.Raw}");
                }
            }
            if (step["actuated"] is JsonArray want)
            {
                var w = want.Select(x => (string)x!).ToList();
                if (!w.SequenceEqual(actuated))
                    throw new ScenarioFailure($"{where}: actuated [{string.Join(", ", actuated)}], expected [{string.Join(", ", w)}]");
            }
            if (step["save"] is JsonObject save)
                foreach (var (name, ptr) in save)
                    vars[name] = Pointer(reply.Body, (string)ptr!)?.ToJsonString() is { } json ? JsonNode.Parse(json) : null;
        }
    }

    /// <summary>
    /// Subset match: every key of an expected object must match the actual one (expected null:
    /// absent or null); arrays match element-wise with the same length; "&lt;any&gt;" matches anything present.
    /// Numbers compare as numbers. Returns null on a match, else what differs and where.
    /// </summary>
    public static string? Match(JsonNode? expected, JsonNode? actual, string at)
    {
        if (expected is null) return actual is null ? null : $"{Show(at)}: expected absent or null, got {actual.ToJsonString()}";
        if (expected is JsonValue ev && ev.TryGetValue<string>(out var es) && es == "<any>")
            return actual is null ? $"{Show(at)}: expected a value, got nothing" : null;
        if (actual is null) return $"{Show(at)}: expected {expected.ToJsonString()}, got nothing";
        switch (expected)
        {
            case JsonObject eo:
                if (actual is not JsonObject ao) return $"{Show(at)}: expected an object, got {actual.ToJsonString()}";
                foreach (var (k, v) in eo)
                {
                    var r = Match(v, ao.TryGetPropertyValue(k, out var av) ? av : null, $"{at}/{k}");
                    if (r is not null) return r;
                }
                return null;
            case JsonArray ea:
                if (actual is not JsonArray aa || aa.Count != ea.Count)
                    return $"{Show(at)}: expected {ea.ToJsonString()}, got {actual.ToJsonString()}";
                for (var i = 0; i < ea.Count; i++)
                {
                    var r = Match(ea[i], aa[i], $"{at}/{i}");
                    if (r is not null) return r;
                }
                return null;
            default:
                var e = (JsonValue)expected;
                if (e.TryGetValue<double>(out var ed))
                    return actual is JsonValue an && an.TryGetValue<double>(out var ad) && Math.Abs(ad - ed) < 1e-9
                        ? null : $"{Show(at)}: expected {ed.ToString(CultureInfo.InvariantCulture)}, got {actual.ToJsonString()}";
                return expected.ToJsonString() == actual.ToJsonString() ? null : $"{Show(at)}: expected {expected.ToJsonString()}, got {actual.ToJsonString()}";
        }
    }

    private static string Show(string at) => at.Length == 0 ? "/" : at;

    public static JsonNode? Pointer(JsonNode? node, string pointer)
    {
        if (pointer.Length == 0) return node;
        foreach (var part in pointer.TrimStart('/').Split('/'))
        {
            node = node switch
            {
                JsonObject o => o.TryGetPropertyValue(part, out var v) ? v : null,
                JsonArray a when int.TryParse(part, out var i) && i < a.Count => a[i],
                _ => null,
            };
            if (node is null) return null;
        }
        return node;
    }

    /// <summary>Replaces every string "$name" with the saved value (a whole-string match only).</summary>
    private static JsonNode? Substitute(JsonNode? node, Dictionary<string, JsonNode?> vars)
    {
        switch (node)
        {
            case JsonObject o:
            {
                var copy = new JsonObject();
                foreach (var (k, v) in o) copy[k] = Substitute(v, vars);
                return copy;
            }
            case JsonArray a:
            {
                var copy = new JsonArray();
                foreach (var v in a) copy.Add(Substitute(v, vars));
                return copy;
            }
            case JsonValue v when v.TryGetValue<string>(out var s) && s.Length > 1 && s[0] == '$' && vars.TryGetValue(s.Substring(1), out var val):
                return val is null ? null : JsonNode.Parse(val.ToJsonString());
            default:
                return node is null ? null : JsonNode.Parse(node.ToJsonString());
        }
    }
}
