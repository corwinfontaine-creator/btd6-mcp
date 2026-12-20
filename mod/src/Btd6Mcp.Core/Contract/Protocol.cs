using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace Btd6Mcp.Core.Contract;

/// <summary>Bridge protocol constants (design §2.1).</summary>
public static class ProtocolInfo
{
    public const int Major = 1;
    public const int Minor = 10;
    public const string Version = "1.10";
    public const string PathPrefix = "/v1/";
    public const string VersionHeader = "X-Btd6Mcp-Protocol";
    public const int DefaultPort = 7643;
    public const int MaxWaitMs = 25000;
}

/// <summary>The five endpoints, the path after <c>/v1/</c>.</summary>
public static class Endpoints
{
    public const string Hello = "hello";
    public const string Observe = "observe";
    public const string Run = "run";
    public const string Await = "await";
    public const string Cancel = "cancel";
}

/// <summary>An HTTP request as the Endpoint hands it to the Dispatcher, token already checked.</summary>
/// <param name="Endpoint">The path after <c>/v1/</c>, normally one of <see cref="Endpoints"/>.</param>
/// <param name="ProtocolHeader">The <c>X-Btd6Mcp-Protocol</c> value, for example "1.0"; null if absent.</param>
/// <param name="Body">The JSON body as sent.</param>
public sealed record WireRequest(string Endpoint, string? ProtocolHeader, string Body);

/// <summary>What the Endpoint writes back: an HTTP status and a JSON body.</summary>
public sealed record WireResponse(int Status, string Body);

/// <summary><c>{port, token}</c> in <c>&lt;game&gt;/UserData/btd6-mcp/connection.json</c>.</summary>
public sealed record ConnectionInfo(int Port, string Token);

/// <summary>A Plan's effect class; the ActionGate keys on it (ADR 0005). Wire: "read", "wait", "action", "purchase".</summary>
public enum PlanKind { Read, Wait, Action, Purchase }

/// <summary>One entry of <c>hello.plans</c>.</summary>
public sealed record PlanInfo(string Name, PlanKind Kind);

/// <summary>The <c>hello</c> reply (not an envelope).</summary>
/// <param name="Capabilities">Capability name (for example "lens.hero", "prim.Prime.shop_item") to its state.</param>
/// <param name="TryUnproven">True when the mod's <c>try-unproven</c> switch is on, so the Ability
/// Targets and Power input classes that have not run live (<c>AbilityInputs.Unproven</c>,
/// <c>PowerInputs.Unproven</c>) report ok; absent otherwise.</param>
public sealed record HelloView(
    string Protocol,
    string Mod,
    string Game,
    string ModHelper,
    string WorksOn,
    string Session,
    IReadOnlyList<PlanInfo> Plans,
    IReadOnlyList<string> Lenses,
    IReadOnlyDictionary<string, CapabilityStatus> Capabilities,
    bool? TryUnproven = null);

/// <summary><c>observe</c> body.</summary>
public sealed record ObserveRequest(IReadOnlyList<string> Lenses, ObserveArgs? Args = null);

/// <summary><c>observe.args</c>: <c>{tower: 7, placement: {type, x, y}, names, ui}</c>.</summary>
public sealed record ObserveArgs(int? Tower = null, PlacementQuery? Placement = null, string? Names = null, string? Ui = null);

/// <summary><c>run</c> body. <paramref name="WaitMs"/>: 0..25000.</summary>
public sealed record RunRequest(string Plan, JsonObject? Args = null, int WaitMs = 0, bool? Confirm = null, string? QuoteId = null);

/// <summary><c>await</c> body. <paramref name="WaitMs"/>: 0..25000.</summary>
public sealed record AwaitRequest(string Ticket, int WaitMs = 0);

/// <summary><c>cancel</c> body.</summary>
public sealed record CancelRequest(string Ticket);
