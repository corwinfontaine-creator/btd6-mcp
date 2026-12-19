namespace Btd6Mcp.Core.Contract;

/// <summary>
/// The outcome of one <c>Actuate</c>. Usually <c>pending</c> when returned: the game's own
/// callback arrives frames later, and the settled receipt appears in a later
/// <see cref="Observation.Receipts"/> under the same <see cref="Id"/>.
/// </summary>
/// <param name="Status">One of <see cref="ReceiptStatus"/>.</param>
/// <param name="TowerId">The new Tower's id when a placement was accepted.</param>
/// <param name="Reason">When rejected: one of <see cref="RejectionReasons"/>.</param>
/// <param name="Raw">Anything the game said verbatim, for diagnostics.</param>
/// <param name="Capture">For an accepted <see cref="Primitive.Capture"/>: the image and its samples.</param>
public sealed record Receipt(
    string Id,
    string Status,
    int? TowerId = null,
    string? Reason = null,
    string? Raw = null,
    CaptureView? Capture = null);

/// <summary>Values of <see cref="Receipt.Status"/>.</summary>
public static class ReceiptStatus
{
    public const string Pending = "pending";
    public const string Accepted = "accepted";
    public const string Rejected = "rejected";
}
