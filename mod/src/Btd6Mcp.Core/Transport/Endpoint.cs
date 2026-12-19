using System;
using System.Collections.Generic;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Dispatch;

namespace Btd6Mcp.Core.Transport;

/// <summary>A request as a listener adapter read it off the socket.</summary>
/// <param name="Headers">Header names lower-cased.</param>
/// <param name="Body">Null when the body was over <see cref="Endpoint.MaxBodyBytes"/>.</param>
public sealed record IncomingRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers, byte[]? Body);

/// <summary>The internal seam between the Endpoint and a socket API (design §1.1).</summary>
public interface IListener
{
    /// <summary>Bind 127.0.0.1 (or localhost) on <paramref name="port"/> and serve until <see cref="Stop"/>.</summary>
    void Start(int port, Func<IncomingRequest, Task<WireResponse>> onRequest);
    void Stop();
    string Name { get; }
}

public enum ListenerKind
{
    /// <summary>HttpListener on 127.0.0.1, then on localhost, then the TcpListener (research §3.3).</summary>
    Auto,
    Http,
    HttpLocalhost,
    Tcp,
}

/// <summary>
/// The bridge's HTTP front (design §1.1): loopback only, POST /v1/&lt;endpoint&gt;, bearer token
/// compared in constant time, size limits. 401, 404 and 426 for the path are answered here; the
/// Dispatcher answers the rest. Never touches a game object (ADR 0003): it only calls the handler,
/// which queues main-thread work.
/// </summary>
public sealed class Endpoint
{
    public const int MaxBodyBytes = 1 << 20;

    private readonly ListenerKind _kind;
    private readonly Action<string> _log;
    private IListener? _listener;
    private byte[] _token = Array.Empty<byte>();
    private Func<WireRequest, Task<WireResponse>> _handler = _ => Task.FromResult(new WireResponse(500, "{}"));

    public Endpoint(ListenerKind kind = ListenerKind.Auto, Action<string>? log = null)
    {
        _kind = kind;
        _log = log ?? (_ => { });
    }

    /// <summary>
    /// The loopback rule every listener applies before it reads a body (research README §5): null
    /// for a loopback peer, else a 403. http.sys picks a prefix by the Host header, not the socket
    /// address, so a LAN peer can reach an HttpListener bound to "127.0.0.1"; this closes that.
    /// </summary>
    public static WireResponse? RefuseUnlessLoopback(IPAddress? remote)
    {
        if (remote is not null && remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
        if (remote is not null && IPAddress.IsLoopback(remote)) return null;
        return Dispatcher.Transport(403, TransportErrors.Unauthorized,
            "The bridge answers loopback callers only.", new JsonObject { ["remote"] = remote?.ToString() });
    }

    /// <summary>The adapter that bound, once started.</summary>
    public string? ListenerName => _listener?.Name;

    public void Start(ConnectionInfo info, Func<WireRequest, Task<WireResponse>> handler)
    {
        _token = Encoding.UTF8.GetBytes(info.Token);
        _handler = handler;
        var candidates = _kind switch
        {
            ListenerKind.Http => new IListener[] { new HttpListenerAdapter("127.0.0.1") },
            ListenerKind.HttpLocalhost => new IListener[] { new HttpListenerAdapter("localhost") },
            ListenerKind.Tcp => new IListener[] { new TcpLoopbackAdapter() },
            _ => new IListener[] { new HttpListenerAdapter("127.0.0.1"), new HttpListenerAdapter("localhost"), new TcpLoopbackAdapter() },
        };
        Exception? last = null;
        foreach (var l in candidates)
        {
            try
            {
                l.Start(info.Port, Process);
                _listener = l;
                _log($"btd6-mcp bridge listening on {info.Port} ({l.Name})");
                return;
            }
            catch (Exception e)
            {
                last = e;
                _log($"btd6-mcp: {l.Name} failed on {info.Port}: {e.Message}");
            }
        }
        throw new InvalidOperationException($"No listener could bind port {info.Port}.", last);
    }

    public void Stop()
    {
        _listener?.Stop();
        _listener = null;
    }

    private async Task<WireResponse> Process(IncomingRequest req)
    {
        try
        {
            if (!Authorized(req))
                return Dispatcher.Transport(401, TransportErrors.Unauthorized,
                    "Missing or wrong bearer token; read it from connection.json.", null);
            if (req.Method != "POST")
                return Dispatcher.Transport(400, TransportErrors.BadRequest, "Use POST.", new JsonObject { ["method"] = req.Method });

            var path = req.Path;
            var q = path.IndexOf('?');
            if (q >= 0) path = path.Substring(0, q);
            if (!path.StartsWith(ProtocolInfo.PathPrefix, StringComparison.Ordinal))
            {
                if (path.Length > 2 && path[0] == '/' && path[1] == 'v')
                    return Dispatcher.Transport(426, TransportErrors.ProtocolMismatch,
                        $"This mod serves {ProtocolInfo.PathPrefix} only.", new JsonObject { ["supported"] = ProtocolInfo.Version, ["path"] = path });
                return Dispatcher.Transport(404, TransportErrors.UnknownPlan, $"Nothing at {path}.", new JsonObject { ["path"] = path });
            }
            if (req.Body is null)
                return Dispatcher.Transport(400, TransportErrors.BadRequest, $"The body is over {MaxBodyBytes} bytes.", null);

            req.Headers.TryGetValue(ProtocolInfo.VersionHeader.ToLowerInvariant(), out var version);
            var wire = new WireRequest(path.Substring(ProtocolInfo.PathPrefix.Length), version, Encoding.UTF8.GetString(req.Body));
            return await _handler(wire).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            return Dispatcher.Transport(500, TransportErrors.Internal, e.Message, null);
        }
    }

    private bool Authorized(IncomingRequest req)
    {
        if (!req.Headers.TryGetValue("authorization", out var auth) || !auth.StartsWith("Bearer ", StringComparison.Ordinal))
            return false;
        var given = Encoding.UTF8.GetBytes(auth.Substring("Bearer ".Length).Trim());
        return CryptographicOperations.FixedTimeEquals(given, _token);
    }
}
