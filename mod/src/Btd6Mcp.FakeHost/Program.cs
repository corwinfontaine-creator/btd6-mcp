// Btd6Mcp.FakeHost: serves the real Core and Endpoint over FakeWorld on a loopback port, for the
// TS HttpBridge end-to-end job (design §5, seam 4).
//
//   dotnet Btd6Mcp.FakeHost.dll --port 7650 --connection-dir <dir> [--scenario protocol/scenarios/x.json]
//                               [--clock demand|realtime] [--listener auto|http|tcp] [--session s-test]
//
// Writes <dir>/connection.json ({port, token}), then prints one JSON line to stdout:
//   {"ready":true,"port":7650,"connectionFile":"...","listener":"HttpListener 127.0.0.1","session":"s-test"}
// and serves until stdin closes or Ctrl+C (with --no-stdin, until Ctrl+C or the process is killed). --scenario takes a scenario file (its "world") or a bare
// world object. Scenario files are JSON, not YAML, so no parser dependency is needed.
// Besides /v1/hello..cancel it answers /v1/_fake/world, /v1/_fake/frames, /v1/_fake/reset and
// /v1/_fake/actuated (see HostRig). --clock demand (the default) steps frames only while a request
// waits on the main thread, so replies match the recorded cassettes.

using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Dispatch;
using Btd6Mcp.Core.Transport;
using Btd6Mcp.Testing;

var port = ProtocolInfo.DefaultPort;
string? dir = null, scenario = null;
var clock = FrameClock.Demand;
var listener = ListenerKind.Auto;
var session = "s-test";
var watchStdin = true;

for (var i = 0; i < args.Length; i++)
{
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
    switch (args[i])
    {
        case "--port": port = int.Parse(Next()); break;
        case "--connection-dir": dir = Next(); break;
        case "--scenario": scenario = Next(); break;
        case "--clock": clock = Next() == "realtime" ? FrameClock.Realtime : FrameClock.Demand; break;
        case "--listener":
            listener = Next() switch { "http" => ListenerKind.Http, "tcp" => ListenerKind.Tcp, _ => ListenerKind.Auto };
            break;
        case "--session": session = Next(); break;
        case "--no-stdin": watchStdin = false; break;
        case "-h":
        case "--help":
            Console.Error.WriteLine("usage: Btd6Mcp.FakeHost --port N --connection-dir DIR [--scenario FILE] [--clock demand|realtime] [--listener auto|http|tcp] [--session ID] [--no-stdin]");
            return 0;
        default:
            Console.Error.WriteLine($"unknown argument {args[i]}");
            return 2;
    }
}
dir ??= Path.Combine(Path.GetTempPath(), "btd6-fakehost");

var world = new WorldSpec();
if (scenario is not null)
{
    var root = JsonNode.Parse(File.ReadAllText(scenario), documentOptions: new System.Text.Json.JsonDocumentOptions
    {
        CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true,
    }) as JsonObject;
    world = WorldSpec.From(root?["world"] ?? root);
}

var info = CoreRig.TestHost with { Session = session };
using var host = new HostRig(world, port, dir, listener, clock, info, msg => Console.Error.WriteLine(msg));
Console.Out.WriteLine(new JsonObject
{
    ["ready"] = true,
    ["port"] = port,
    ["connectionFile"] = Path.GetFullPath(Path.Combine(dir, ConnectionFile.FileName)),
    ["listener"] = host.ListenerName,
    ["session"] = session,
}.ToJsonString());
Console.Out.Flush();

var stop = new ManualResetEventSlim();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Set(); };
if (watchStdin) new Thread(() =>
{
    try { while (Console.In.Read() >= 0) { } } catch { /* no stdin */ }
    stop.Set();
}) { IsBackground = true }.Start();
stop.Wait();
return 0;
