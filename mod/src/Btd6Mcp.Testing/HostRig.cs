using System;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Dispatch;
using Btd6Mcp.Core.Transport;

namespace Btd6Mcp.Testing;

/// <summary>How the pump thread advances frames.</summary>
public enum FrameClock
{
    /// <summary>Only while a request waits on the main thread: replies are the same on every run.</summary>
    Demand,

    /// <summary>60 frames per second, like the game: Rounds run on while nobody asks.</summary>
    Realtime,
}

/// <summary>
/// Core and FakeWorld behind the real Endpoint on a loopback port, with a pump thread standing
/// in for the game's OnUpdate. Used by the Endpoint suite and by FakeHost. Besides /v1/hello..cancel
/// it serves test-only endpoints under <c>/v1/_fake/</c> (same token): <c>world</c> (a world op),
/// <c>frames</c> <c>{n}</c>, <c>reset</c> <c>{world}</c> and <c>actuated</c>.
/// </summary>
public sealed class HostRig : IScenarioTarget, IDisposable
{
    private readonly object _gate = new();
    private readonly FrameClock _clock;
    private readonly HostInfo _info;
    private readonly Endpoint _endpoint;
    private readonly HttpClient _http;
    private readonly Thread _pump;
    private volatile bool _running = true;
    private volatile CoreRig _rig;

    public HostRig(WorldSpec spec, int port, string connectionDir, ListenerKind kind = ListenerKind.Auto,
        FrameClock clock = FrameClock.Demand, HostInfo? info = null, Action<string>? log = null)
    {
        _clock = clock;
        _info = info ?? CoreRig.TestHost;
        _rig = new CoreRig(spec, host: _info);
        Connection = ConnectionFile.LoadOrCreate(connectionDir, port);
        _endpoint = new Endpoint(kind, log);
        _endpoint.Start(Connection, Handle);
        _http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(60) };
        _pump = new Thread(Pump) { IsBackground = true, Name = "fake OnUpdate" };
        _pump.Start();
    }

    public ConnectionInfo Connection { get; }
    public string? ListenerName => _endpoint.ListenerName;
    public CoreRig Rig => _rig;

    private Task<WireResponse> Handle(WireRequest req)
    {
        if (!req.Endpoint.StartsWith("_fake/", StringComparison.Ordinal)) return _rig.Core.Handle(req);
        try { return Task.FromResult(Admin(req.Endpoint.Substring(6), JsonNode.Parse(string.IsNullOrEmpty(req.Body) ? "{}" : req.Body) as JsonObject ?? new JsonObject())); }
        catch (Exception e) { return Task.FromResult(Dispatcher.Transport(400, TransportErrors.BadRequest, e.Message, null)); }
    }

    private WireResponse Admin(string what, JsonObject body)
    {
        lock (_gate)
        {
            switch (what)
            {
                case "world": _rig.World.Apply(body); break;
                case "frames": _rig.Frames.Step((int?)body["n"] ?? 1); break;
                case "reset": _rig = new CoreRig(WorldSpec.From(body["world"]), host: _info); break;
                case "actuated":
                    var arr = new JsonArray();
                    foreach (var p in _rig.World.Actuated) arr.Add(p.GetType().Name);
                    return new WireResponse(200, new JsonObject { ["ok"] = true, ["actuated"] = arr }.ToJsonString());
                default: return Dispatcher.Transport(404, TransportErrors.UnknownPlan, $"No fake endpoint {what}.", null);
            }
            return new WireResponse(200, new JsonObject { ["ok"] = true, ["frame"] = _rig.Frames.Frame }.ToJsonString());
        }
    }

    private void Pump()
    {
        var sw = Stopwatch.StartNew();
        var idle = 0;
        while (_running)
        {
            if (_clock == FrameClock.Realtime)
            {
                var due = (long)(sw.Elapsed.TotalSeconds * ManualFrames.Fps);
                lock (_gate) while (_rig.Frames.Frame < due) _rig.Frames.Step();
                Thread.Sleep(2);
                continue;
            }
            bool stepped;
            lock (_gate)
            {
                stepped = _rig.Core.Dispatcher.NeedsFrames;
                if (stepped) _rig.Frames.Step();
            }
            if (stepped) { idle = 0; continue; }
            if (++idle < 2000) Thread.Yield();
            else Thread.Sleep(1);
        }
    }

    // ---------------- IScenarioTarget ----------------

    public bool IsHttp => true;

    /// <param name="auth">null: the right token; "none": no header; "bad": a wrong token.</param>
    public Reply Call(string endpoint, string body, string? protocolHeader, string? auth = null, string? path = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, path ?? ProtocolInfo.PathPrefix + endpoint)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        if (auth != "none")
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth == "bad" ? new string('0', 64) : Connection.Token);
        if (protocolHeader is not null) req.Headers.TryAddWithoutValidation(ProtocolInfo.VersionHeader, protocolHeader);
        using var res = _http.Send(req);
        var text = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        return new Reply((int)res.StatusCode, JsonNode.Parse(text)!, text, body);
    }

    public T WithWorld<T>(Func<FakeWorld, T> action)
    {
        lock (_gate) return action(_rig.World);
    }

    public void StepFrames(int n)
    {
        lock (_gate) _rig.Frames.Step(n);
    }

    public void Dispose()
    {
        _running = false;
        _pump.Join(TimeSpan.FromSeconds(2));
        _endpoint.Stop();
        _http.Dispose();
    }
}
