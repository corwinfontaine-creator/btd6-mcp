using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Btd6Mcp.Core;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Dispatch;
using Btd6Mcp.Core.Events;

namespace Btd6Mcp.Testing;

/// <summary>A reply as the TS side would parse it.</summary>
public sealed record Reply(int Status, JsonNode Body, string Raw, string? RequestBody = null)
{
    public bool Ok => (bool?)Body["ok"] == true;
    public string? ErrorCode => (string?)Body["error"]?["code"] ?? (Status != 200 ? (string?)Body["code"] : null);
    public JsonNode? Result => Body["result"];
    public string? Ticket => (string?)Body["pending"]?["ticket"];
    public override string ToString() => $"{Status} {Raw}";
}

/// <summary>
/// Core composed over FakeWorld and ManualFrames, as the mod composes it over the game. Frames
/// advance only while a request needs the main thread (<see cref="Dispatcher.NeedsFrames"/>), so a
/// run is the same every time.
/// </summary>
public sealed class CoreRig : IScenarioTarget
{
    public static readonly HostInfo TestHost = new("0.1.0-test", "58.2", "3.6.15", "58.2", "s-test");

    public CoreRig(string worldJson, Dictionary<string, string>? degraded = null, HostInfo? host = null)
        : this(WorldSpec.Parse(worldJson), degraded, host) { }

    public CoreRig(WorldSpec spec, Dictionary<string, string>? degraded = null, HostInfo? host = null)
    {
        if (degraded is not null) foreach (var kv in degraded) spec.Degraded[kv.Key] = kv.Value;
        Spec = spec;
        Journal = new Journal();
        Frames = new ManualFrames();
        World = new FakeWorld(spec, Journal);
        Core = new ModCore(World, Frames, Journal, host ?? TestHost);
        Frames.OnUpdate(World.Tick);
        Frames.OnUpdate(() => Core.Tick(TimeSpan.FromMilliseconds(50)));
    }

    public WorldSpec Spec { get; }
    public Journal Journal { get; }
    public ManualFrames Frames { get; }
    public FakeWorld World { get; }
    public ModCore Core { get; }

    public Task<WireResponse> SendAsync(string endpoint, string body, string? protocolHeader = ProtocolInfo.Version) =>
        Core.Handle(new WireRequest(endpoint, protocolHeader, body));

    /// <summary>Sends and steps frames until the reply is there.</summary>
    public Reply Send(string endpoint, string body, string? protocolHeader = ProtocolInfo.Version)
    {
        var task = SendAsync(endpoint, body, protocolHeader);
        Pump(task);
        var res = task.Result;
        return new Reply(res.Status, JsonNode.Parse(res.Body)!, res.Body, body);
    }

    public Reply Run(string plan, JsonObject? args = null, int waitMs = ProtocolInfo.MaxWaitMs, bool? confirm = null, string? quoteId = null)
    {
        var body = new JsonObject { ["plan"] = plan, ["args"] = args ?? new JsonObject(), ["waitMs"] = waitMs };
        if (confirm is not null) body["confirm"] = confirm;
        if (quoteId is not null) body["quoteId"] = quoteId;
        return Send("run", body.ToJsonString());
    }

    public Reply Run(string plan, string argsJson, int waitMs = ProtocolInfo.MaxWaitMs, bool? confirm = null, string? quoteId = null) =>
        Run(plan, (JsonObject)JsonNode.Parse(argsJson)!, waitMs, confirm, quoteId);

    public Reply Await(string ticket, int waitMs = ProtocolInfo.MaxWaitMs) =>
        Send("await", new JsonObject { ["ticket"] = ticket, ["waitMs"] = waitMs }.ToJsonString());

    public Reply Observe(params string[] lenses)
    {
        var arr = new JsonArray();
        foreach (var l in lenses) arr.Add(l);
        return Send("observe", new JsonObject { ["lenses"] = arr }.ToJsonString());
    }

    /// <summary>
    /// Steps frames while the Dispatcher needs them, and otherwise waits (without stepping) for
    /// the HTTP-side continuation to finish. Fails after <paramref name="maxFrames"/> frames.
    /// </summary>
    public void Pump(Task task, int maxFrames = 1_000_000)
    {
        var frames = 0;
        var idle = Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            if (Core.Dispatcher.NeedsFrames)
            {
                Frames.Step();
                idle.Restart();
                if (++frames > maxFrames) throw new TimeoutException($"No reply after {maxFrames} frames.");
            }
            else
            {
                if (idle.Elapsed > TimeSpan.FromSeconds(30)) throw new TimeoutException("No reply and no frames needed.");
                Thread.Yield();
            }
        }
    }

    /// <summary>Advance the game by <paramref name="n"/> frames with no request waiting.</summary>
    public void Step(int n) => Frames.Step(n);

    public static CoreRig For(Scenario s) => new(WorldSpec.From(s.World));

    bool IScenarioTarget.IsHttp => false;

    Reply IScenarioTarget.Call(string endpoint, string body, string? protocolHeader, string? auth, string? path) =>
        Send(endpoint, body, protocolHeader);

    T IScenarioTarget.WithWorld<T>(Func<FakeWorld, T> action) => action(World);

    void IScenarioTarget.StepFrames(int n) => Frames.Step(n);
}
