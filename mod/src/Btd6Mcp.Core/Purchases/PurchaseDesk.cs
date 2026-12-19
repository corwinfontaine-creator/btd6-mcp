using System;
using System.Collections.Generic;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Core.Purchases;

public abstract record Redemption
{
    private Redemption() { }

    /// <summary>The quote is live and the shown price matches: press the game's buy button.</summary>
    public sealed record Proceed(Quote Quote) : Redemption;

    /// <summary>The game shows another price now; nothing bought. A fresh quote at the new price.</summary>
    public sealed record PriceChanged(Quote Fresh) : Redemption;

    public sealed record Expired : Redemption;

    /// <summary>No live quote has this id (never issued, already used, cleared, or another item).</summary>
    public sealed record Unknown : Redemption;
}

/// <summary>
/// Quotes for Purchases (design §1.1): bound to the item and price, single use, 120 s expiry,
/// cleared when the Screen leaves the shop it was issued on, and gone when the mod restarts
/// (nothing is persisted). There is no way to commit without a quote id.
/// </summary>
public sealed class PurchaseDesk
{
    public const int ExpirySec = 120;

    private sealed record Entry(Quote Quote, string Screen, double IssuedAt);

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _live = new();
    private readonly Func<double> _now;
    private int _next;

    public PurchaseDesk(Func<double> now) => _now = now;

    public Quote Issue(string item, double price, string currency, double balance, string screen)
    {
        lock (_gate)
        {
            var q = new Quote($"q{++_next}", item, price, currency, balance, balance - price, ExpirySec);
            _live[q.QuoteId] = new Entry(q, screen, _now());
            return q;
        }
    }

    public Redemption Redeem(string? quoteId, string item, double priceShownNow, double balance, string screen)
    {
        lock (_gate)
        {
            if (quoteId is null || !_live.TryGetValue(quoteId, out var e) || e.Quote.Item != item || e.Screen != screen)
                return new Redemption.Unknown();
            _live.Remove(quoteId); // single use, whatever the outcome
            if (_now() - e.IssuedAt > ExpirySec) return new Redemption.Expired();
            if (priceShownNow != e.Quote.Price) return new Redemption.PriceChanged(IssueLocked(item, priceShownNow, e.Quote.Currency, balance, screen));
            return new Redemption.Proceed(e.Quote);
        }
    }

    /// <summary>Called with the Screen of every reply: a quote dies when the Screen leaves its shop.</summary>
    public void NoteScreen(string screen)
    {
        lock (_gate)
        {
            var gone = new List<string>();
            foreach (var kv in _live) if (kv.Value.Screen != screen) gone.Add(kv.Key);
            foreach (var k in gone) _live.Remove(k);
        }
    }

    private Quote IssueLocked(string item, double price, string currency, double balance, string screen)
    {
        var q = new Quote($"q{++_next}", item, price, currency, balance, balance - price, ExpirySec);
        _live[q.QuoteId] = new Entry(q, screen, _now());
        return q;
    }
}
