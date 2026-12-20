using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Transport;
using Btd6Mcp.Testing;

namespace Btd6Mcp.Core.Tests;

/// <summary>
/// Seam 2: the Endpoint over a real loopback socket, for both listener adapters, with a pump
/// thread standing in for OnUpdate. This suite also records protocol/cassettes.
/// </summary>
public sealed class EndpointTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "btd6-ep-" + Guid.NewGuid().ToString("N").Substring(0, 8));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private const string InMatch = """
        {
          "screen": "in_match",
          "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false },
          "match": { "cash": 650, "roundFrames": 600 },
          "towerTypes": [ { "id": "DartMonkey", "name": "Dart Monkey", "cost": 200 } ]
        }
        """;

    private HostRig Host(ListenerKind kind, string world = InMatch) =>
        new(WorldSpec.Parse(world), FreePort(), _dir, kind);

    public static TheoryData<ListenerKind> Kinds => new() { ListenerKind.Http, ListenerKind.Tcp };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void The_listener_binds_loopback_and_answers_hello(ListenerKind kind)
    {
        using var host = Host(kind);

        var r = host.Call("hello", "{}", "1.0");

        Assert.Equal(200, r.Status);
        Assert.Equal("1.10", (string?)r.Body["protocol"]);
        Assert.Contains("127.0.0.1", host.ListenerName);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Transport_errors_are_401_400_404_and_426(ListenerKind kind)
    {
        using var host = Host(kind);

        Assert.Equal(401, host.Call("hello", "{}", "1.0", auth: "none").Status);
        Assert.Equal(401, host.Call("hello", "{}", "1.0", auth: "bad").Status);
        Assert.Equal(400, host.Call("observe", "{oops", "1.0").Status);
        Assert.Equal(404, host.Call("hello", "{}", "1.0", path: "/status").Status);
        Assert.Equal(426, host.Call("hello", "{}", "1.0", path: "/v2/hello").Status);
        Assert.Equal(426, host.Call("hello", "{}", null).Status);
        var unauthorized = host.Call("hello", "{}", "1.0", auth: "bad");
        Assert.Equal("unauthorized", (string?)unauthorized.Body["code"]);
    }

    [Theory]
    [InlineData("192.168.1.20")]
    [InlineData("10.0.0.5")]
    [InlineData("fe80::1")]
    public void A_peer_that_is_not_loopback_is_refused_with_403(string address)
    {
        var refusal = Endpoint.RefuseUnlessLoopback(IPAddress.Parse(address));

        Assert.NotNull(refusal);
        Assert.Equal(403, refusal!.Status);
        var body = JsonNode.Parse(refusal.Body)!;
        Assert.Equal("unauthorized", (string?)body["code"]);
        Assert.False((bool)body["retryable"]!);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("::ffff:127.0.0.1")]
    public void A_loopback_peer_is_let_through(string address) =>
        Assert.Null(Endpoint.RefuseUnlessLoopback(IPAddress.Parse(address)));

    [Fact]
    public void A_peer_with_no_known_address_is_refused() =>
        Assert.Equal(403, Endpoint.RefuseUnlessLoopback(null)!.Status);

    [Theory]
    [InlineData("GARBAGE\r\n\r\n")]
    [InlineData("POST /v1/hello HTTP/1.1\r\nHost: 127.0.0.1\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n")]
    public async Task The_tcp_listener_answers_a_malformed_request_with_the_usual_error_body(string raw)
    {
        using var host = Host(ListenerKind.Tcp);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, host.Connection.Port);
        var stream = client.GetStream();
        var bytes = Encoding.ASCII.GetBytes(raw);
        await stream.WriteAsync(bytes);

        using var reader = new StreamReader(stream, Encoding.UTF8);
        var response = await reader.ReadToEndAsync();
        var body = JsonNode.Parse(response.Substring(response.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4))!;

        Assert.StartsWith("HTTP/1.1 400 ", response);
        Assert.Equal("bad_request", (string?)body["code"]);
        Assert.NotNull((string?)body["message"]);
        Assert.False((bool)body["retryable"]!);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void A_body_over_one_mebibyte_is_400(ListenerKind kind)
    {
        using var host = Host(kind);

        var huge = "{\"lenses\":[\"screen\"],\"pad\":\"" + new string('x', Endpoint.MaxBodyBytes + 10) + "\"}";
        var r = host.Call("observe", huge, "1.0");

        Assert.Equal(400, r.Status);
    }

    [Fact]
    public void Connection_json_is_created_on_first_run_and_reused()
    {
        var port = FreePort();
        string token;
        using (var first = new HostRig(WorldSpec.Parse(InMatch), port, _dir, ListenerKind.Tcp))
            token = first.Connection.Token;

        Assert.Matches("^[0-9a-f]{64}$", token);
        var file = JsonNode.Parse(File.ReadAllText(Path.Combine(_dir, "connection.json")))!;
        Assert.Equal(port, (int)file["port"]!);
        Assert.Equal(token, (string?)file["token"]);

        var other = FreePort();
        using var second = new HostRig(WorldSpec.Parse(InMatch), other, _dir, ListenerKind.Tcp);
        Assert.Equal(token, second.Connection.Token);
        Assert.Equal(other, (int)JsonNode.Parse(File.ReadAllText(Path.Combine(_dir, "connection.json")))!["port"]!);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Twenty_parallel_calls_are_all_drained_by_the_pump(ListenerKind kind)
    {
        using var host = Host(kind);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{host.Connection.Port}") };

        var calls = Enumerable.Range(0, 20).Select(async i =>
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/v1/run")
            {
                Content = new StringContent($$$"""{"plan":"check_placement","args":{"towerType":"DartMonkey","at":{"x":{{{i * 5 - 50}}},"y":40}},"waitMs":25000}""",
                    Encoding.UTF8, "application/json"),
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Connection.Token);
            req.Headers.Add(ProtocolInfo.VersionHeader, "1.0");
            using var res = await http.SendAsync(req);
            return (Status: (int)res.StatusCode, Body: JsonNode.Parse(await res.Content.ReadAsStringAsync())!);
        }).ToList();
        var replies = await Task.WhenAll(calls);

        Assert.All(replies, r => Assert.Equal(200, r.Status));
        Assert.All(replies, r => Assert.True((bool)r.Body["result"]!["canPlace"]!));
        Assert.Equal(20, replies.Select(r => (double)r.Body["result"]!["at"]!["x"]!).Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void A_25_second_long_poll_is_cut_short_when_the_plan_ends(ListenerKind kind)
    {
        using var host = Host(kind);
        var pending = host.Call("run", """{"plan":"play_round","args":{},"waitMs":0}""", "1.0");
        Assert.Equal("t1", (string?)pending.Body["pending"]!["ticket"]);

        var sw = Stopwatch.StartNew();
        var done = host.Call("await", """{"ticket":"t1","waitMs":25000}""", "1.0");

        Assert.Equal("round_end", (string?)done.Body["result"]!["ended"]);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"took {sw.Elapsed}");
    }

    // ---------------- cassettes ----------------

    public static TheoryData<string, ListenerKind> ScenarioAndKind()
    {
        var d = new TheoryData<string, ListenerKind>();
        foreach (var s in Scenarios.LoadAll())
        {
            d.Add(s.Name, ListenerKind.Http);
            d.Add(s.Name, ListenerKind.Tcp);
        }
        return d;
    }

    /// <summary>
    /// Every scenario over real HTTP, recorded. The recording must equal the committed cassette:
    /// a change to what goes on the wire needs a protocol minor bump and a re-record
    /// (<c>BTD6_RECORD_CASSETTES=1 dotnet test</c>).
    /// </summary>
    [Theory]
    [MemberData(nameof(ScenarioAndKind))]
    public void Scenario_over_http_matches_its_cassette(string name, ListenerKind kind)
    {
        var scenario = Scenarios.LoadAll().Single(s => s.Name == name);
        using var host = new HostRig(WorldSpec.From(scenario.World), FreePort(), _dir, kind);

        var recorded = Cassettes.Record(scenario, host);

        var path = Cassettes.PathFor(name);
        if (Environment.GetEnvironmentVariable(Cassettes.RecordEnv) == "1" && kind == ListenerKind.Http)
        {
            Cassettes.Write(path, recorded);
            return;
        }
        Assert.True(File.Exists(path), $"No cassette for {name}; record it with {Cassettes.RecordEnv}=1.");
        var committed = Cassettes.Read(path);
        if (committed.SequenceEqual(recorded)) return;

        var first = committed.Zip(recorded).Select((p, i) => (p, i)).FirstOrDefault(x => x.p.First != x.p.Second);
        var diff = first.p.First is null ? $"line counts {committed.Length} vs {recorded.Count}"
            : $"line {first.i + 1}:\n  committed: {first.p.First}\n  recorded:  {first.p.Second}";
        Assert.Fail(Cassettes.ProtocolOf(committed) == ProtocolInfo.Version
            ? $"Cassette drift without a protocol minor bump ({name}, {diff}). What goes on the wire changed: bump ProtocolInfo.Minor (and the TS mirror), then re-record with {Cassettes.RecordEnv}=1."
            : $"The protocol minor changed since {name} was recorded; re-record with {Cassettes.RecordEnv}=1 ({diff}).");
    }

    [Fact]
    public void Every_cassette_belongs_to_a_scenario_and_carries_the_current_protocol()
    {
        var scenarios = Scenarios.LoadAll().Select(s => s.Name).ToHashSet();
        foreach (var file in Directory.GetFiles(Path.Combine(Scenarios.ProtocolDir(), "cassettes"), "*.jsonl"))
        {
            Assert.Contains(Path.GetFileNameWithoutExtension(file), scenarios);
            Assert.All(Cassettes.Read(file), line => Assert.Equal(ProtocolInfo.Version, (string?)JsonNode.Parse(line)!["protocol"]));
        }
    }
}
