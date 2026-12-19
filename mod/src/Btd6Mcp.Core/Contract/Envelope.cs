using System.Text.Json.Nodes;

namespace Btd6Mcp.Core.Contract;

/// <summary>
/// The reply to every bridge call that reaches the Dispatcher (design §2.2). Game outcomes,
/// refusals included, are HTTP 200 with an envelope; HTTP status covers transport only.
/// </summary>
/// <param name="Ok">True on success or while pending; false with <see cref="Error"/>.</param>
/// <param name="Screen">Read in the same frame as the reply, on every response.</param>
/// <param name="Seq">Journal sequence number at reply time.</param>
/// <param name="Result">Plan- or lens-specific payload. Absent while pending.</param>
/// <param name="Pending">Set when a Plan outlived <c>waitMs</c>; collect it with <c>await</c>.</param>
/// <param name="Match">Present while a Match exists.</param>
/// <param name="Board">Attached whenever <c>screen.id</c> is in_match, victory or defeat.</param>
/// <param name="Error">Set when <see cref="Ok"/> is false.</param>
/// <param name="Data">The lenses an <c>observe</c> call asked for, keyed by lens name.</param>
public sealed record Envelope(
    bool Ok,
    ScreenView Screen,
    long Seq,
    JsonNode? Result = null,
    Pending? Pending = null,
    MatchView? Match = null,
    BoardView? Board = null,
    ErrorBody? Error = null,
    JsonObject? Data = null);

/// <summary>A Plan still running on the main thread.</summary>
public sealed record Pending(string Ticket, JsonNode? Progress = null);

/// <summary>The Match the player is in. <see cref="Id"/> is ours, not the game's (for example "m-7f3a").</summary>
public sealed record MatchView(string Id, bool ActionsAllowed);

/// <summary>An error inside an envelope (design §2.3). <see cref="Code"/> is one of <see cref="ErrorCodes"/>.</summary>
public sealed record ErrorBody(string Code, string Message, bool Retryable = false, JsonNode? Details = null);
