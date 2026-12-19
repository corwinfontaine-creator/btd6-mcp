using System;
using System.Threading.Tasks;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Dispatch;
using Btd6Mcp.Core.Events;
using Btd6Mcp.Core.Plans;
using Btd6Mcp.Core.Ports;
using Btd6Mcp.Core.Purchases;
using Btd6Mcp.Core.Runtime;
using Btd6Mcp.Core.Transport;

namespace Btd6Mcp.Core;

/// <summary>
/// Core wired together, for a composition root (ModEntry in the game, FakeHost, tests).
/// The world given here is the raw adapter; the Dispatcher wraps it in GatedWorld itself, so no
/// composition can forget the gate.
///
/// <code>
/// var core = new ModCore(new GameWorld(journal), new MelonFrameHost(), journal, info);
/// core.StartEndpoint(connectionDir);          // OnApplicationStart
/// core.Tick(TimeSpan.FromMilliseconds(4));    // OnUpdate, main thread
/// core.Stop();                                // OnApplicationQuit
/// </code>
/// </summary>
public sealed class ModCore
{
    public ModCore(IGameWorld world, IFrameHost host, Journal journal, HostInfo info, PlanCatalog? catalog = null)
    {
        World = world;
        Host = host;
        Journal = journal;
        Catalog = catalog ?? new PlanCatalog();
        Desk = new PurchaseDesk(() => host.Now);
        Runner = new PlanRunner(host, journal);
        Dispatcher = new Dispatcher(world, Runner, Catalog, journal, Desk, host, info);
    }

    public IGameWorld World { get; }
    public IFrameHost Host { get; }
    public Journal Journal { get; }
    public PlanCatalog Catalog { get; }
    public PurchaseDesk Desk { get; }
    public PlanRunner Runner { get; }
    public Dispatcher Dispatcher { get; }
    public Endpoint? Endpoint { get; private set; }

    /// <summary>Main thread, once per frame.</summary>
    public void Tick(TimeSpan budget) => Runner.Tick(budget);

    public Task<WireResponse> Handle(WireRequest request) => Dispatcher.Handle(request);

    /// <summary>
    /// Writes or reuses <c>connection.json</c> in <paramref name="connectionDir"/> and starts listening on
    /// 127.0.0.1 (HttpListener, then localhost, then a TcpListener). Returns the port and token.
    /// </summary>
    public ConnectionInfo StartEndpoint(string connectionDir, int port = ProtocolInfo.DefaultPort,
        ListenerKind kind = ListenerKind.Auto, Action<string>? log = null)
    {
        var info = ConnectionFile.LoadOrCreate(connectionDir, port);
        Endpoint = new Endpoint(kind, log);
        Endpoint.Start(info, Dispatcher.Handle);
        return info;
    }

    public void Stop() => Endpoint?.Stop();
}
