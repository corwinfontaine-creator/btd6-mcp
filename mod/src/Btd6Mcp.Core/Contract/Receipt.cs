using System.Collections.Generic;

namespace Btd6Mcp.Core.Contract;

/// <summary>
/// The outcome of one <c>Actuate</c>. Usually <c>pending</c> when returned: the game's own
/// callback arrives frames later, and the settled receipt appears in a later
/// <see cref="Observation.Receipts"/> under the same <see cref="Id"/>.
/// </summary>
/// <param name="Status">One of <see cref="ReceiptStatus"/>.</param>
/// <param name="TowerId">The new Tower's id when a placement was accepted; for a primed Ability's Commit, the Tower the game used it on.</param>
/// <param name="Reason">When rejected: one of <see cref="RejectionReasons"/>.</param>
/// <param name="Raw">Anything the game said verbatim, for diagnostics.</param>
/// <param name="Capture">Set on an accepted <c>Capture</c> receipt: the frame and its sample points.</param>
/// <param name="At">On an accepted Commit of a primed Ability with a position: the point the game itself
/// recorded as the Ability Target, read back; null when it could not be read.</param>
public sealed record Receipt(string Id, string Status, int? TowerId = null, string? Reason = null, string? Raw = null,
    CaptureView? Capture = null, WorldPosition? At = null);

/// <summary>
/// One captured frame (ADR 0008): a JPEG and World Position to pixel sample pairs for AffineFit.
/// </summary>
/// <param name="JpegBase64">The frame as JPEG, base64.</param>
/// <param name="Samples">Pixel positions are Unity screen points: origin at the BOTTOM-left, as
/// <c>Camera.WorldToScreenPoint</c> gives them. AffineFit flips them to the image's top-left origin.</param>
public sealed record CaptureView(string JpegBase64, int Width, int Height, IReadOnlyList<SamplePair> Samples);

/// <summary>A World Position and where it appears on screen (bottom-left origin).</summary>
public sealed record SamplePair(WorldPosition World, double Px, double Py);

/// <summary>Values of <see cref="Receipt.Status"/>.</summary>
public static class ReceiptStatus
{
    public const string Pending = "pending";
    public const string Accepted = "accepted";
    public const string Rejected = "rejected";
}
