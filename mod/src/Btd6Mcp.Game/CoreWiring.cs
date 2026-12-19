using System;
using Btd6Mcp.Core.Ports;

namespace Btd6Mcp.Game;

/// <summary>
/// Game events ModEntry's Mod Helper hooks report, for Core's Journal (design §1.1). Rounds are
/// numbered from 1 as the player sees them; Tower Ids are the game's own.
/// </summary>
public interface IJournalSink
{
    void RoundStarted(int round);
    void RoundEnded(int round);
    void Leaked(int layers);
    void Victory();
    void Defeat();
    void TowerPlaced(int towerId, string towerType);
    void TowerUpgraded(int towerId, string tiers);
    void TowerSold(int towerId, double refund);
    void AbilityCast(int towerId, string ability);
    void HeroLevelled(int towerId, int level);
    void MatchStarted();
    void MatchRestarted();
    void MatchQuit();
}

/// <summary>What ModEntry drives once Core is built: the per-frame tick, the journal, and shutdown.</summary>
public interface ICoreRuntime : IJournalSink
{
    /// <summary>Drain main-thread jobs for up to <paramref name="budget"/> (design: 4 ms per frame).</summary>
    void Tick(TimeSpan budget);

    /// <summary>Stop the Endpoint and cancel running Plans (mod_restarted).</summary>
    void Stop();
}

/// <summary>
/// The one place that names Core's runtime modules. Core (Endpoint, Dispatcher, PlanRunner,
/// PlanCatalog, GatedWorld, Journal) is built on a parallel branch, so this file is the
/// integration point: the integrator replaces <see cref="Build"/>'s body with the wiring below,
/// using Core's real constructor signatures.
///
/// <code>
/// var gated    = new GatedWorld(world);
/// var journal  = new Journal();
/// var runner   = new PlanRunner(gated, frames, journal);
/// var dispatch = new Dispatcher(runner, PlanCatalog.Default, journal, hello);
/// var endpoint = new Endpoint();
/// endpoint.Start(ConnectionFile.LoadOrCreate(connectionDir, ProtocolInfo.DefaultPort), dispatch.Handle);
/// return new Runtime(runner, journal, endpoint);   // Tick → runner.Tick; events → journal.Append; Stop → endpoint.Stop
/// </code>
/// </summary>
internal static class CoreWiring
{
    /// <param name="world">The game, ungated: Core wraps it in GatedWorld.</param>
    /// <param name="frames">The frame host Core's PlanRunner starts coroutines on.</param>
    /// <param name="connectionDir"><c>&lt;game&gt;/UserData/btd6-mcp</c>, where connection.json lives.</param>
    /// <param name="log">MelonLogger.</param>
    public static ICoreRuntime Build(IGameWorld world, IFrameHost frames, string connectionDir, Action<string> log)
    {
        log("Core runtime is not wired into this build yet (CoreWiring.Build); the bridge is not listening.");
        return new Unwired();
    }

    /// <summary>Stands in until Core is merged: ticks nothing, drops events.</summary>
    private sealed class Unwired : ICoreRuntime
    {
        public void Tick(TimeSpan budget) { }
        public void Stop() { }
        public void RoundStarted(int round) { }
        public void RoundEnded(int round) { }
        public void Leaked(int layers) { }
        public void Victory() { }
        public void Defeat() { }
        public void TowerPlaced(int towerId, string towerType) { }
        public void TowerUpgraded(int towerId, string tiers) { }
        public void TowerSold(int towerId, double refund) { }
        public void AbilityCast(int towerId, string ability) { }
        public void HeroLevelled(int towerId, int level) { }
        public void MatchStarted() { }
        public void MatchRestarted() { }
        public void MatchQuit() { }
    }
}
