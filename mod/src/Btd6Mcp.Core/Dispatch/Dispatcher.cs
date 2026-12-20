using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Events;
using Btd6Mcp.Core.Gate;
using Btd6Mcp.Core.Helpers;
using Btd6Mcp.Core.Plans;
using Btd6Mcp.Core.Ports;
using Btd6Mcp.Core.Purchases;
using Btd6Mcp.Core.Runtime;

namespace Btd6Mcp.Core.Dispatch;

/// <summary>Versions and the boot id reported by <c>hello</c>.</summary>
public sealed record HostInfo(string Mod, string Game, string ModHelper, string WorksOn, string Session);

/// <summary>
/// The bridge's one handler (design §1.1): version check, routing of the five endpoints, JSON,
/// Plan resolution, the waitMs race and error mapping; and inside the main-thread job the
/// Screen read, the settle wait, the gate by Plan kind, the required-Screen and capability
/// checks, and attaching screen, board and seq to every envelope. Never throws.
/// </summary>
public sealed class Dispatcher
{
    public const double SettleTimeoutSec = 10;
    private const int CancelWaitMs = 2000;

    private static readonly LensSet EnvelopeLenses = new(new[] { Lenses.Screen, Lenses.Match, Lenses.Board });

    private readonly IGameWorld _raw;
    private readonly GatedWorld _gated;
    private readonly PlanRunner _runner;
    private readonly PlanCatalog _catalog;
    private readonly Journal _journal;
    private readonly PurchaseDesk _desk;
    private readonly IFrameHost _host;
    private readonly HostInfo _info;
    private readonly ConcurrentDictionary<Ticket, int> _waiting = new();

    public Dispatcher(IGameWorld world, PlanRunner runner, PlanCatalog catalog, Journal journal, PurchaseDesk desk,
        IFrameHost host, HostInfo info)
    {
        _raw = world;
        _gated = new GatedWorld(world);
        _runner = runner;
        _catalog = catalog;
        _journal = journal;
        _desk = desk;
        _host = host;
        _info = info;
    }

    /// <summary>
    /// True while a request is waiting on the main thread: a queued job, or a running Plan some
    /// request awaits. Hosts that step frames on demand (tests, FakeHost) step only then, so a
    /// recording is the same on every run.
    /// </summary>
    public bool NeedsFrames => _runner.QueuedJobs > 0 || _waiting.Any(kv => kv.Value > 0 && !kv.Key.IsDone);

    public async Task<WireResponse> Handle(WireRequest req)
    {
        try
        {
            if (!VersionOk(req.ProtocolHeader))
                return Transport(426, TransportErrors.ProtocolMismatch,
                    $"This mod speaks bridge protocol {ProtocolInfo.Version}; send {ProtocolInfo.VersionHeader}: {ProtocolInfo.Major}.<minor>.",
                    new JsonObject { ["supported"] = ProtocolInfo.Version, ["got"] = req.ProtocolHeader });

            JsonObject body;
            try
            {
                var node = string.IsNullOrWhiteSpace(req.Body) ? new JsonObject() : JsonNode.Parse(req.Body);
                if (node is not JsonObject o) return BadRequest(new ArgError("", "the body must be a JSON object"));
                body = o;
            }
            catch (JsonException e)
            {
                return BadRequest(new ArgError("", "malformed JSON: " + e.Message));
            }

            return req.Endpoint switch
            {
                Endpoints.Hello => await Hello(),
                Endpoints.Observe => await Observe(body),
                Endpoints.Run => await Run(body),
                Endpoints.Await => await Await(body),
                Endpoints.Cancel => await Cancel(body),
                _ => Transport(404, TransportErrors.UnknownPlan, $"No endpoint \"{req.Endpoint}\" in /v1/.",
                    new JsonObject { ["endpoint"] = req.Endpoint }),
            };
        }
        catch (Exception e)
        {
            return Transport(500, TransportErrors.Internal, $"{e.GetType().Name}: {e.Message}", null);
        }
    }

    private static bool VersionOk(string? header)
    {
        if (header is null) return false;
        var parts = header.Split('.');
        return parts.Length == 2 && int.TryParse(parts[0], out var major) && major == ProtocolInfo.Major
               && int.TryParse(parts[1], out var minor) && minor >= 0;
    }

    // ---- hello ----

    private async Task<WireResponse> Hello()
    {
        var caps = await _runner.OnMain(() => _raw.Probe());
        var hello = new HelloView(ProtocolInfo.Version, _info.Mod, _info.Game, _info.ModHelper, _info.WorksOn, _info.Session,
            _catalog.All.Select(p => new PlanInfo(p.Name, p.Kind)).ToList(),
            Lenses.All,
            new SortedDictionary<string, CapabilityStatus>(caps.Entries.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal));
        return new WireResponse(200, Wire.Serialize(hello));
    }

    // ---- observe ----

    private async Task<WireResponse> Observe(JsonObject body)
    {
        var errors = new List<ArgError>();
        var lenses = new List<string>();
        if (body["lenses"] is JsonArray arr && arr.Count > 0)
        {
            for (var i = 0; i < arr.Count; i++)
            {
                var name = arr[i] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
                if (name is null || !Lenses.All.Contains(name)) errors.Add(new ArgError($"/lenses/{i}", "unknown lens; one of " + string.Join(", ", Lenses.All)));
                else if (!lenses.Contains(name)) lenses.Add(name);
            }
        }
        else errors.Add(new ArgError("/lenses", "required: a non-empty array of lens names"));

        var args = new ArgReader(body["args"] as JsonObject, "/args", errors);
        if (body["args"] is not null and not JsonObject) errors.Add(new ArgError("/args", "must be an object"));
        var tower = args.Int("tower");
        var placementArgs = args.Object("placement");
        var pType = placementArgs?.String("type", required: true);
        var px = placementArgs?.Number("x", required: true);
        var py = placementArgs?.Number("y", required: true);
        var namesKind = args.String("names");
        var uiPath = args.String("ui");
        if (lenses.Contains(Lenses.Tower) && tower is null && !args.Has("tower")) errors.Add(new ArgError("/args/tower", "required by the tower lens"));
        if (lenses.Contains(Lenses.Placement) && placementArgs is null && !args.Has("placement")) errors.Add(new ArgError("/args/placement", "required by the placement lens"));
        if (lenses.Contains(Lenses.Names) && namesKind is null && !args.Has("names")) errors.Add(new ArgError("/args/names", "required by the names lens"));
        if (errors.Count > 0) return BadRequest(errors.ToArray());

        var read = lenses.Contains(Lenses.Screen) ? lenses : lenses.Prepend(Lenses.Screen).ToList();
        // The tower lens needs the board to tell a taken Tier 5 from a Profile lock (TierFiveRule).
        if (lenses.Contains(Lenses.Tower) && !read.Contains(Lenses.Board)) read = read.Append(Lenses.Board).ToList();
        var set = new LensSet(read,
            tower, pType is null || px is null || py is null ? null : new PlacementQuery(pType, px.Value, py.Value), namesKind, uiPath);

        var env = await _runner.OnMain(() =>
        {
            var caps = _raw.Probe();
            foreach (var l in lenses)
                if (!caps.IsOk("lens." + l))
                    return Snapshot(null, null, Unsupported("lens." + l, caps));
            if (lenses.Any(Lenses.InMatchOnly.Contains))
            {
                var screen = _raw.Observe(new LensSet(new[] { Lenses.Screen })).Screen.Id;
                if (!ScreenRoutes.MatchScreens.Contains(screen))
                {
                    var expected = new[] { ScreenIds.InMatch };
                    return Snapshot(null, null, Errors.WrongScreen(expected, screen, ScreenRoutes.SuggestFor(expected, screen)).Error);
                }
            }
            var obs = _raw.Observe(set);
            if (obs.Tower is { } detail) obs = obs with { Tower = TierFiveRule.Classify(detail, obs.Board?.Towers) };
            var data = new JsonObject();
            foreach (var l in lenses)
            {
                var node = LensNode(l, obs);
                if (node is not null) data[l] = node;
            }
            return Snapshot(null, null, null, data);
        });
        return Ok(env);
    }

    private JsonNode? LensNode(string lens, Observation o)
    {
        object? v = lens switch
        {
            Lenses.Screen => o.Screen,
            Lenses.Match => o.Match is { } m ? m with { ActionsAllowed = Allowed(o.Screen.Mode) } : null,
            Lenses.Board => o.Board,
            Lenses.Tower => o.Tower,
            Lenses.TowerTypes => o.TowerTypes,
            Lenses.Placement => o.Placement,
            Lenses.Map => o.Map,
            Lenses.Hero => o.Hero,
            Lenses.Inventory => o.Inventory,
            Lenses.Profile => o.Profile,
            Lenses.Names => o.Names,
            Lenses.Ui => o.Ui,
            _ => null,
        };
        return v is null ? null : JsonSerializer.SerializeToNode(v, v.GetType(), Wire.Options);
    }

    // ---- run ----

    private async Task<WireResponse> Run(JsonObject body)
    {
        var top = new ArgReader(body, "");
        var planName = top.String("plan", required: true);
        var waitMs = top.Int("waitMs", min: 0, max: ProtocolInfo.MaxWaitMs) ?? 0;
        var confirm = top.Bool("confirm");
        var quoteId = top.String("quoteId");
        if (body["args"] is not null and not JsonObject) top.Invalid("args", "must be an object");
        if (!top.Ok) return BadRequest(top.Errors.ToArray());

        var resolved = _catalog.Resolve(planName!, body["args"] as JsonObject);
        if (resolved.UnknownPlan)
            return Transport(404, TransportErrors.UnknownPlan, $"No Plan named \"{planName}\".",
                new JsonObject { ["plan"] = planName });
        if (resolved.Errors.Count > 0) return BadRequest(resolved.Errors.ToArray());
        var bound = resolved.Plan!;

        var ticket = _runner.Submit(bound, out var busy);
        if (ticket is null)
        {
            var err = new ErrorBody(ErrorCodes.Busy, $"Another Action is running ({busy!.PlanName}, ticket {busy.Id}). Wait for it or cancel it.", true,
                new JsonObject { ["ticket"] = busy.Id, ["plan"] = busy.PlanName });
            return Ok(await _runner.OnMain(() => Snapshot(null, null, err)));
        }

        var first = await _runner.OnMain(() =>
        {
            var ctx = new PlanContext(bound.Spec, _gated, _journal, _desk, _host, confirm, quoteId);
            _runner.Start(ticket, Preamble(ctx).Concat(bound.Run(ctx)), ctx, _raw, Finish);
            if (ticket.IsDone) return ticket.Done.Result;
            return waitMs == 0 ? PendingEnvelope(ticket) : null;
        });
        return Ok(first ?? await WaitOrPending(ticket, waitMs));
    }

    /// <summary>Settle, gate, popup, Screen and capability checks, in the frame the Plan starts.</summary>
    private IEnumerable<Step> Preamble(PlanContext ctx)
    {
        var spec = ctx.Spec;
        var start = _host.Now;
        var screen = _raw.Observe(new LensSet(new[] { Lenses.Screen })).Screen;
        // A popup on top of a load pauses the load until it is answered (live, 58.2), so a Plan that may
        // act on popups (press_popup) must not wait for a settle the popup itself blocks.
        var popupBlocksSettle = screen.Popup is not null && spec.AllowsPopup;
        if ((screen.Transitioning || screen.Loading) && !popupBlocksSettle)
        {
            var settle = new Settle();
            do
            {
                if (_host.Now - start > SettleTimeoutSec)
                    throw new PlanFailedException(ErrorCodes.NotSettled,
                        "The game is loading or changing Screens; try again shortly.",
                        new JsonObject { ["retryAfterMs"] = 1000 }, retryable: true);
                yield return Step.NextFrame;
                screen = _raw.Observe(new LensSet(new[] { Lenses.Screen })).Screen;
            } while (!settle.Count(Settle.Still(screen)));
        }

        if (ActionGate.Decide(spec.Kind, screen.Mode) == GateDecision.Refuse)
            throw new PlanFailedException(ActionGate.Refusal(screen.Mode));
        if (screen.Popup is not null && !spec.AllowsPopup)
            throw Errors.UnexpectedPopup(screen.Popup);
        if (spec.RequiredScreens is { } req && !req.Contains(screen.Id))
            throw Errors.WrongScreen(req, screen.Id, ScreenRoutes.SuggestFor(spec, screen.Id));

        var caps = _raw.Probe();
        foreach (var need in spec.Needs)
            if (!caps.IsOk(need))
                throw new PlanFailedException(Unsupported(need, caps));

        yield return new Step.StartClock();
    }

    // ---- await / cancel ----

    private async Task<WireResponse> Await(JsonObject body)
    {
        var top = new ArgReader(body, "");
        var id = top.String("ticket", required: true);
        var waitMs = top.Int("waitMs", min: 0, max: ProtocolInfo.MaxWaitMs) ?? 0;
        if (!top.Ok) return BadRequest(top.Errors.ToArray());

        var ticket = _runner.Find(id!);
        if (ticket is null) return Ok(await _runner.OnMain(() => Snapshot(null, null, UnknownTicket(id!))));

        var first = await _runner.OnMain(() =>
            ticket.IsDone ? ticket.Done.Result : waitMs == 0 ? PendingEnvelope(ticket) : null);
        return Ok(first ?? await WaitOrPending(ticket, waitMs));
    }

    private async Task<WireResponse> Cancel(JsonObject body)
    {
        var top = new ArgReader(body, "");
        var id = top.String("ticket", required: true);
        if (!top.Ok) return BadRequest(top.Errors.ToArray());

        var ticket = _runner.Find(id!);
        if (ticket is null) return Ok(await _runner.OnMain(() => Snapshot(null, null, UnknownTicket(id!))));
        _runner.Cancel(id!);
        return Ok(await WaitOrPending(ticket, CancelWaitMs));
    }

    private async Task<Envelope> WaitOrPending(Ticket t, int waitMs)
    {
        _waiting.AddOrUpdate(t, 1, (_, n) => n + 1);
        try
        {
            var done = await Task.WhenAny(t.Done, Task.Delay(waitMs)).ConfigureAwait(false);
            if (done == t.Done) return await t.Done.ConfigureAwait(false);
        }
        finally
        {
            _waiting.AddOrUpdate(t, 0, (_, n) => n - 1);
            if (_waiting.TryGetValue(t, out var n) && n <= 0) _waiting.TryRemove(t, out _);
        }
        return await _runner.OnMain(() => t.IsDone ? t.Done.Result : PendingEnvelope(t));
    }

    private static ErrorBody UnknownTicket(string id) => new(ErrorCodes.Cancelled,
        $"No ticket {id} in this mod session; the mod restarted or the ticket expired.", false,
        new JsonObject { ["reason"] = CancelReasons.ModRestarted, ["ticket"] = id });

    // ---- envelopes (main thread) ----

    private Envelope Finish(PlanOutcome o) => Snapshot(o.Error is null ? o.Result : null, null, o.Error);

    private Envelope PendingEnvelope(Ticket t) => Snapshot(null, new Pending(t.Id, t.Progress), null);

    private Envelope Snapshot(JsonNode? result, Pending? pending, ErrorBody? error, JsonObject? data = null)
    {
        Observation obs;
        try { obs = _raw.Observe(EnvelopeLenses); }
        catch (Exception e)
        {
            obs = new Observation(new ScreenView(ScreenIds.Loading, Loading: true));
            error ??= new ErrorBody(ErrorCodes.GameException, $"{e.GetType().Name}: {e.Message}", false,
                new JsonObject { ["type"] = e.GetType().Name, ["frame"] = _host.Frame });
            result = null;
        }
        _desk.NoteScreen(obs.Screen.Id);
        var inMatchScreen = ScreenRoutes.MatchScreens.Contains(obs.Screen.Id);
        var match = obs.Match is { } m ? m with { ActionsAllowed = Allowed(obs.Screen.Mode) } : null;
        return new Envelope(error is null, obs.Screen, _journal.Seq, result, pending, match,
            inMatchScreen ? obs.Board : null, error, data);
    }

    private static bool Allowed(ModeFacts? mode) => ActionGate.Decide(PlanKind.Action, mode) == GateDecision.Allow;

    private static ErrorBody Unsupported(string capability, Capabilities caps) => Errors.Unsupported(capability, caps);

    // ---- wire ----

    private static WireResponse Ok(Envelope e) => new(200, Wire.Serialize(e));

    private static WireResponse BadRequest(params ArgError[] errors) =>
        Transport(400, TransportErrors.BadRequest,
            "The request does not match the schema: " + string.Join("; ", errors.Select(e => $"{(e.Pointer.Length == 0 ? "/" : e.Pointer)} {e.Message}")),
            new JsonObject { ["errors"] = ArgReader.ToJson(errors) });

    public static WireResponse Transport(int status, string code, string message, JsonObject? details) =>
        new(status, Wire.Serialize(new ErrorBody(code, message, status == 500, details)));
}
