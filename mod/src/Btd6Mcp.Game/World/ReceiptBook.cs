using System;
using System.Collections.Generic;
using System.Globalization;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Game.World;

/// <summary>
/// Receipts for issued primitives. <c>Actuate</c> opens one as pending; the game's own
/// <c>Action&lt;bool&gt;</c> callback, a finished coroutine, or a settle check run on a later
/// <c>Observe</c> closes it. Main thread only (the game's callbacks run on the main thread).
/// </summary>
internal sealed class ReceiptBook
{
    private const int Keep = 256;

    private readonly Dictionary<string, Entry> _entries = new();
    private readonly Queue<string> _order = new();
    private long _next;

    /// <summary>
    /// A check run on each later Observe while the receipt is pending. Return a settled receipt
    /// to close it, or null to keep waiting.
    /// </summary>
    public delegate Receipt? Settle(Receipt pending, long framesSinceIssue);

    private sealed class Entry
    {
        public Receipt Receipt = null!;
        public long IssuedFrame;
        public Settle? Settle;
    }

    public Receipt Open(long frame, Settle? settle = null)
    {
        var id = "r" + (++_next).ToString(CultureInfo.InvariantCulture);
        var receipt = new Receipt(id, ReceiptStatus.Pending);
        _entries[id] = new Entry { Receipt = receipt, IssuedFrame = frame, Settle = settle };
        _order.Enqueue(id);
        while (_order.Count > Keep) _entries.Remove(_order.Dequeue());
        return receipt;
    }

    /// <summary>A receipt that is settled at once, for an input the game refused before it was issued.</summary>
    public Receipt Rejected(long frame, string reason, string? raw = null)
    {
        var r = Open(frame);
        return Close(r.Id, r with { Status = ReceiptStatus.Rejected, Reason = reason, Raw = raw });
    }

    public Receipt Accepted(long frame, string? raw = null)
    {
        var r = Open(frame);
        return Close(r.Id, r with { Status = ReceiptStatus.Accepted, Raw = raw });
    }

    /// <summary>Settle a receipt. A receipt that is already settled stays as it was.</summary>
    public Receipt Close(string id, Receipt settled)
    {
        if (!_entries.TryGetValue(id, out var e)) return settled;
        if (e.Receipt.Status != ReceiptStatus.Pending) return e.Receipt;
        e.Receipt = settled with { Id = id };
        e.Settle = null;
        return e.Receipt;
    }

    public void Accept(string id, int? towerId = null, string? raw = null)
    {
        if (_entries.TryGetValue(id, out var e))
            Close(id, e.Receipt with { Status = ReceiptStatus.Accepted, TowerId = towerId, Raw = raw });
    }

    public void Reject(string id, string reason, string? raw = null)
    {
        if (_entries.TryGetValue(id, out var e))
            Close(id, e.Receipt with { Status = ReceiptStatus.Rejected, Reason = reason, Raw = raw });
    }

    public bool IsPending(string id) =>
        _entries.TryGetValue(id, out var e) && e.Receipt.Status == ReceiptStatus.Pending;

    /// <summary>Run the settle checks of pending receipts, then return the receipts asked for.</summary>
    public IReadOnlyDictionary<string, Receipt> Read(IReadOnlyList<string>? ids, long frame)
    {
        foreach (var e in _entries.Values)
        {
            if (e.Receipt.Status != ReceiptStatus.Pending || e.Settle == null) continue;
            Receipt? settled;
            try
            {
                settled = e.Settle(e.Receipt, frame - e.IssuedFrame);
            }
            catch (Exception ex)
            {
                settled = e.Receipt with { Status = ReceiptStatus.Rejected, Reason = RejectionReasons.Other, Raw = ex.GetType().Name + ": " + ex.Message };
            }
            if (settled != null) Close(e.Receipt.Id, settled);
        }

        var result = new Dictionary<string, Receipt>();
        if (ids == null) return result;
        foreach (var id in ids)
            if (_entries.TryGetValue(id, out var e))
                result[id] = e.Receipt;
        return result;
    }

    /// <summary>Forget everything, for example when the Match is restarted or quit.</summary>
    public void Clear()
    {
        foreach (var e in _entries.Values)
            if (e.Receipt.Status == ReceiptStatus.Pending)
                e.Receipt = e.Receipt with { Status = ReceiptStatus.Rejected, Reason = RejectionReasons.Other, Raw = "match ended" };
    }
}
