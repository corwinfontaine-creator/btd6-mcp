using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Testing;

/// <summary>
/// Request and response pairs on the bridge protocol, one JSON object per line, recorded from a
/// scenario run over real HTTP (design §5). The TS FakeBridge replays them. Each line:
/// <code>{"protocol":"1.4","scenario":..,"step":..,"endpoint":..,"protocolHeader":..,"auth":"valid|none|bad","path"?:..,
///  "request":{..},"status":200,"response":{..}}</code>
/// </summary>
public static class Cassettes
{
    public const string RecordEnv = "BTD6_RECORD_CASSETTES";

    public static string PathFor(string scenario, string? protocolDir = null) =>
        Path.Combine(protocolDir ?? Scenarios.ProtocolDir(), "cassettes", scenario + ".jsonl");

    /// <summary>Runs the scenario against <paramref name="target"/> and returns the cassette lines.</summary>
    public static List<string> Record(Scenario s, IScenarioTarget target)
    {
        var lines = new List<string>();
        Scenarios.Run(s, target, (i, step, reply) =>
        {
            var line = new JsonObject
            {
                ["protocol"] = ProtocolInfo.Version,
                ["scenario"] = s.Name,
                ["step"] = i,
                ["endpoint"] = (string?)step["call"],
                ["protocolHeader"] = step.ContainsKey("protocolHeader") ? (string?)step["protocolHeader"] : ProtocolInfo.Version,
                ["auth"] = (string?)step["auth"] ?? "valid",
            };
            if ((string?)step["path"] is { } p) line["path"] = p;
            line["request"] = JsonNode.Parse(reply.RequestBody ?? "{}");
            line["status"] = reply.Status;
            line["response"] = JsonNode.Parse(reply.Raw);
            lines.Add(line.ToJsonString());
        });
        return lines;
    }

    public static void Write(string path, IReadOnlyList<string> lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join("\n", lines) + "\n");
    }

    public static string[] Read(string path) =>
        File.ReadAllText(path).Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The protocol version a cassette was recorded with (its first line's tag).</summary>
    public static string? ProtocolOf(string[] lines) =>
        lines.Length == 0 ? null : (string?)JsonNode.Parse(lines[0])?["protocol"];
}
