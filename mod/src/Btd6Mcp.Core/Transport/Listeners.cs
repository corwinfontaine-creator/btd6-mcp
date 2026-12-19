using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Dispatch;

namespace Btd6Mcp.Core.Transport;

/// <summary>
/// <see cref="HttpListener"/> on <c>http://127.0.0.1:port/</c> (or localhost). One background
/// accept thread; each request is answered asynchronously so long-polls do not block others.
/// The prefix alone does not keep LAN peers out, so every request first passes
/// <see cref="Endpoint.RefuseUnlessLoopback"/>.
/// </summary>
public sealed class HttpListenerAdapter : IListener
{
    private readonly string _host;
    private HttpListener? _listener;
    private Thread? _thread;

    public HttpListenerAdapter(string host) => _host = host;

    public string Name => $"HttpListener {_host}";

    public void Start(int port, Func<IncomingRequest, Task<WireResponse>> onRequest)
    {
        var l = new HttpListener();
        l.Prefixes.Add($"http://{_host}:{port}/");
        l.Start();
        _listener = l;
        _thread = new Thread(() => Loop(l, onRequest)) { IsBackground = true, Name = "btd6-mcp http" };
        _thread.Start();
    }

    private static void Loop(HttpListener l, Func<IncomingRequest, Task<WireResponse>> onRequest)
    {
        while (l.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = l.GetContext(); }
            catch { return; } // stopped
            _ = Serve(ctx, onRequest);
        }
    }

    private static async Task Serve(HttpListenerContext ctx, Func<IncomingRequest, Task<WireResponse>> onRequest)
    {
        try
        {
            if (Endpoint.RefuseUnlessLoopback(ctx.Request.RemoteEndPoint?.Address) is { } refusal)
            {
                await Respond(ctx, refusal).ConfigureAwait(false);
                return;
            }
            var headers = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string? k in ctx.Request.Headers.AllKeys)
                if (k is not null) headers[k.ToLowerInvariant()] = ctx.Request.Headers[k] ?? "";
            byte[]? body = null;
            if (ctx.Request.ContentLength64 <= Endpoint.MaxBodyBytes)
            {
                using var ms = new MemoryStream();
                var buf = new byte[8192];
                int n;
                while ((n = await ctx.Request.InputStream.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false)) > 0)
                {
                    ms.Write(buf, 0, n);
                    if (ms.Length > Endpoint.MaxBodyBytes) break;
                }
                body = ms.Length > Endpoint.MaxBodyBytes ? null : ms.ToArray();
            }
            var res = await onRequest(new IncomingRequest(ctx.Request.HttpMethod, ctx.Request.RawUrl ?? "/", headers, body)).ConfigureAwait(false);
            await Respond(ctx, res).ConfigureAwait(false);
        }
        catch
        {
            try { ctx.Response.Abort(); } catch { /* client went away */ }
        }
    }

    private static async Task Respond(HttpListenerContext ctx, WireResponse res)
    {
        var bytes = Encoding.UTF8.GetBytes(res.Body);
        ctx.Response.StatusCode = res.Status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
        ctx.Response.Close();
    }

    public void Stop()
    {
        try { _listener?.Stop(); _listener?.Close(); } catch { /* already stopped */ }
        _listener = null;
    }
}

/// <summary>
/// The last fallback: a minimal HTTP/1.1 server over <see cref="TcpListener"/> on the loopback
/// address, with keep-alive and Content-Length bodies (what fetch sends). No chunked requests.
/// </summary>
public sealed class TcpLoopbackAdapter : IListener
{
    private const int MaxHeaderBytes = 16 * 1024;
    private TcpListener? _listener;
    private Thread? _thread;
    private volatile bool _running;

    public string Name => "TcpListener 127.0.0.1";

    public void Start(int port, Func<IncomingRequest, Task<WireResponse>> onRequest)
    {
        var l = new TcpListener(IPAddress.Loopback, port);
        l.Start();
        _listener = l;
        _running = true;
        _thread = new Thread(() =>
        {
            while (_running)
            {
                TcpClient c;
                try { c = l.AcceptTcpClient(); }
                catch { return; }
                _ = Serve(c, onRequest);
            }
        }) { IsBackground = true, Name = "btd6-mcp tcp" };
        _thread.Start();
    }

    private static async Task Serve(TcpClient client, Func<IncomingRequest, Task<WireResponse>> onRequest)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                if (Endpoint.RefuseUnlessLoopback((client.Client.RemoteEndPoint as IPEndPoint)?.Address) is { } refusal)
                {
                    await Write(stream, refusal, close: true).ConfigureAwait(false);
                    return;
                }
                var reader = new BufferedReader(stream);
                while (true)
                {
                    var head = await reader.ReadHeadAsync(MaxHeaderBytes).ConfigureAwait(false);
                    if (head is null) return; // closed
                    var lines = head.Split("\r\n");
                    var first = lines[0].Split(' ');
                    if (first.Length < 3) { await Write(stream, BadRequest("bad request line"), close: true); return; }
                    var headers = new Dictionary<string, string>(StringComparer.Ordinal);
                    for (var i = 1; i < lines.Length; i++)
                    {
                        var colon = lines[i].IndexOf(':');
                        if (colon > 0) headers[lines[i].Substring(0, colon).Trim().ToLowerInvariant()] = lines[i].Substring(colon + 1).Trim();
                    }
                    if (headers.TryGetValue("transfer-encoding", out var te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase))
                    {
                        await Write(stream, BadRequest("chunked bodies are not supported; send Content-Length"), close: true);
                        return;
                    }
                    var length = headers.TryGetValue("content-length", out var cl) && int.TryParse(cl, out var n) ? n : 0;
                    byte[]? body;
                    if (length > Endpoint.MaxBodyBytes) { body = null; await reader.SkipAsync(length).ConfigureAwait(false); }
                    else body = await reader.ReadExactAsync(length).ConfigureAwait(false);
                    if (body is null && length <= Endpoint.MaxBodyBytes) return;

                    var res = await onRequest(new IncomingRequest(first[0], first[1], headers, body)).ConfigureAwait(false);
                    var close = headers.TryGetValue("connection", out var conn) && conn.Equals("close", StringComparison.OrdinalIgnoreCase);
                    await Write(stream, res, close).ConfigureAwait(false);
                    if (close) return;
                }
            }
            catch
            {
                // client went away
            }
        }
    }

    private static WireResponse BadRequest(string message) =>
        Dispatcher.Transport(400, TransportErrors.BadRequest, message, null);

    private static async Task Write(Stream s, WireResponse res, bool close)
    {
        var status = res.Status;
        var bytes = Encoding.UTF8.GetBytes(res.Body);
        var head = $"HTTP/1.1 {status} {Reason(status)}\r\nContent-Type: application/json; charset=utf-8\r\n" +
                   $"Content-Length: {bytes.Length}\r\nConnection: {(close ? "close" : "keep-alive")}\r\n\r\n";
        var h = Encoding.ASCII.GetBytes(head);
        await s.WriteAsync(h, 0, h.Length).ConfigureAwait(false);
        await s.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
        await s.FlushAsync().ConfigureAwait(false);
    }

    private static string Reason(int status) => status switch
    {
        200 => "OK", 400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden", 404 => "Not Found",
        426 => "Upgrade Required", 500 => "Internal Server Error", _ => "Status",
    };

    public void Stop()
    {
        _running = false;
        try { _listener?.Stop(); } catch { /* already stopped */ }
        _listener = null;
    }

    /// <summary>Reads an HTTP head and then exact byte counts from a stream, keeping leftovers.</summary>
    private sealed class BufferedReader
    {
        private readonly Stream _s;
        private readonly byte[] _buf = new byte[8192];
        private int _start, _end;

        public BufferedReader(Stream s) => _s = s;

        private async Task<bool> Fill()
        {
            if (_start == _end) { _start = _end = 0; }
            if (_end == _buf.Length)
            {
                Buffer.BlockCopy(_buf, _start, _buf, 0, _end - _start);
                _end -= _start; _start = 0;
                if (_end == _buf.Length) return false;
            }
            var n = await _s.ReadAsync(_buf, _end, _buf.Length - _end).ConfigureAwait(false);
            if (n <= 0) return false;
            _end += n;
            return true;
        }

        public async Task<string?> ReadHeadAsync(int max)
        {
            var sb = new StringBuilder();
            while (true)
            {
                for (var i = _start; i < _end; i++)
                {
                    sb.Append((char)_buf[i]);
                    var len = sb.Length;
                    if (len >= 4 && sb[len - 4] == '\r' && sb[len - 3] == '\n' && sb[len - 2] == '\r' && sb[len - 1] == '\n')
                    {
                        _start = i + 1;
                        return sb.ToString(0, len - 4);
                    }
                    if (len > max) return null;
                }
                _start = _end;
                if (!await Fill().ConfigureAwait(false)) return null;
            }
        }

        public async Task<byte[]?> ReadExactAsync(int count)
        {
            var result = new byte[count];
            var got = 0;
            while (got < count)
            {
                if (_start == _end && !await Fill().ConfigureAwait(false)) return null;
                var take = Math.Min(count - got, _end - _start);
                Buffer.BlockCopy(_buf, _start, result, got, take);
                _start += take; got += take;
            }
            return result;
        }

        public async Task SkipAsync(int count)
        {
            var left = count;
            while (left > 0)
            {
                if (_start == _end && !await Fill().ConfigureAwait(false)) return;
                var take = Math.Min(left, _end - _start);
                _start += take; left -= take;
            }
        }
    }
}
