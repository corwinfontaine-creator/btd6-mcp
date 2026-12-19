using System;
using System.Text.Json.Nodes;
using Btd6Mcp.Core;
using Btd6Mcp.Core.Dispatch;
using Btd6Mcp.Core.Events;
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

/// <summary>
/// Core wired for the game: <see cref="ModCore"/> over the raw <c>GameWorld</c> (its Dispatcher
/// wraps it in <c>GatedWorld</c>, so no composition root can forget the gate), the
/// <see cref="MelonFrameHost"/>, and the Endpoint serving <c>&lt;game&gt;/UserData/btd6-mcp/connection.json</c>.
/// The hooks' events go to Core's Journal with the same data shapes FakeWorld writes, so Waits
/// behave the same against both worlds.
/// </summary>
internal sealed class CoreRuntime : IJournalSink
{
    private readonly ModCore _core;
    private readonly Func<int> _round;

    private CoreRuntime(ModCore core, Func<int> round)
    {
        _core = core;
        _round = round;
    }

    /// <param name="world">The game, ungated: Core's Dispatcher wraps it in GatedWorld.</param>
    /// <param name="frames">The frame host Core's PlanRunner starts coroutines on.</param>
    /// <param name="connectionDir"><c>&lt;game&gt;/UserData/btd6-mcp</c>, where connection.json lives.</param>
    /// <param name="info">Versions and the boot session id for <c>hello</c>.</param>
    /// <param name="round">The current Round, 1-based, for events the hooks do not number.</param>
    public static CoreRuntime Start(IGameWorld world, IFrameHost frames, string connectionDir, HostInfo info,
        Func<int> round, Action<string> log)
    {
        var core = new ModCore(world, frames, new Journal(), info);
        var connection = core.StartEndpoint(connectionDir, log: log);
        log($"bridge listening on port {connection.Port} ({core.Endpoint?.ListenerName ?? "no listener"})");
        return new CoreRuntime(core, round);
    }

    /// <summary>Main thread, once per frame (design: 4 ms budget).</summary>
    public void Tick(TimeSpan budget) => _core.Tick(budget);

    /// <summary>Stop the Endpoint.</summary>
    public void Stop() => _core.Stop();

    private void Append(string kind, int? round = null, JsonNode? data = null) =>
        _core.Journal.Append(kind, round ?? _round(), data);

    public void RoundStarted(int round) => Append(GameEvents.RoundStarted, round);
    public void RoundEnded(int round) => Append(GameEvents.RoundEnded, round);
    public void Leaked(int layers) => Append(GameEvents.Leaked, data: new JsonObject { ["layers"] = layers });
    public void Victory() => Append(GameEvents.Victory);
    public void Defeat() => Append(GameEvents.Defeat);

    public void TowerPlaced(int towerId, string towerType) =>
        Append(GameEvents.TowerPlaced, data: new JsonObject { ["tower"] = towerId, ["type"] = towerType });

    public void TowerUpgraded(int towerId, string tiers) =>
        Append(GameEvents.TowerUpgraded, data: new JsonObject { ["tower"] = towerId, ["tiers"] = tiers });

    public void TowerSold(int towerId, double refund) =>
        Append(GameEvents.TowerSold, data: new JsonObject { ["tower"] = towerId, ["refund"] = refund });

    public void AbilityCast(int towerId, string ability) =>
        Append(GameEvents.AbilityCast, data: new JsonObject { ["tower"] = towerId, ["ability"] = ability });

    public void HeroLevelled(int towerId, int level) =>
        Append(GameEvents.HeroLevelled, data: new JsonObject { ["tower"] = towerId, ["level"] = level });

    public void MatchStarted() => Append(GameEvents.MatchStarted);
    public void MatchRestarted() => Append(GameEvents.MatchRestarted);
    public void MatchQuit() => Append(GameEvents.MatchQuit);
}
