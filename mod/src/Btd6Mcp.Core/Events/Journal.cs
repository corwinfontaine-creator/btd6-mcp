using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace Btd6Mcp.Core.Events;

/// <summary>One thing that happened in the game, with its Journal sequence number.</summary>
/// <param name="Kind">One of <see cref="GameEvents"/>.</param>
/// <param name="Round">The Round it concerns, numbered from 1 as the player sees it (game value + 1).</param>
public sealed record GameEvent(long Seq, string Kind, int? Round = null, JsonNode? Data = null);

/// <summary>Values of <see cref="GameEvent.Kind"/>.</summary>
public static class GameEvents
{
    public const string RoundStarted = "round_started";
    public const string RoundEnded = "round_ended";
    public const string Leaked = "leaked";
    public const string Victory = "victory";
    public const string Defeat = "defeat";
    public const string TowerPlaced = "tower_placed";
    public const string TowerUpgraded = "tower_upgraded";
    public const string TowerSold = "tower_sold";
    public const string AbilityCast = "ability_cast";
    public const string HeroLevelled = "hero_levelled";
    public const string MatchStarted = "match_started";
    public const string MatchRestarted = "match_restarted";
    public const string MatchQuit = "match_quit";
}

/// <summary>
/// A sequence-numbered ring of game events (design §1.1). Written on the main thread by
/// GameWorld's hooks or by FakeWorld. Waits match on <c>seq &gt; sinceSeq</c>, so an event that
/// fires before a wait is registered is not missed.
/// </summary>
public sealed class Journal
{
    private readonly object _gate = new();
    private readonly GameEvent[] _ring;
    private long _seq;

    public Journal(int capacity = 1024) => _ring = new GameEvent[capacity];

    /// <summary>The sequence number of the newest event; 0 before any.</summary>
    public long Seq { get { lock (_gate) return _seq; } }

    public GameEvent Append(string kind, int? round = null, JsonNode? data = null)
    {
        lock (_gate)
        {
            var e = new GameEvent(++_seq, kind, round, data);
            _ring[(int)(e.Seq % _ring.Length)] = e;
            return e;
        }
    }

    /// <summary>Events with <c>Seq &gt; seq</c> still in the ring, oldest first.</summary>
    public IReadOnlyList<GameEvent> Since(long seq)
    {
        lock (_gate)
        {
            var list = new List<GameEvent>();
            var from = System.Math.Max(seq + 1, _seq - _ring.Length + 1);
            for (var s = from; s <= _seq; s++)
            {
                var e = _ring[(int)(s % _ring.Length)];
                if (e is not null && e.Seq == s) list.Add(e);
            }
            return list;
        }
    }
}
