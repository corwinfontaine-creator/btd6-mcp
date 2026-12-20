using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Helpers;

namespace Btd6Mcp.Core.Plans;

/// <summary>
/// What a Plan yields to the PlanRunner. Observe and Actuate are calls on <see cref="PlanContext"/>
/// (they run in the current frame); the steps here say how time passes and how the Plan ends.
/// </summary>
public abstract record Step
{
    private Step() { }

    /// <summary>Wait <paramref name="N"/> frames (at least one).</summary>
    public sealed record Frames(int N) : Step;

    /// <summary>Resume at the end of this frame (screenshots).</summary>
    public sealed record EndOfFrame : Step;

    /// <summary>The preamble is done: the Plan's own deadline starts now. Yielded by the Dispatcher.</summary>
    public sealed record StartClock : Step;

    /// <summary>Report progress; the next <c>pending</c> envelope carries it.</summary>
    public sealed record Progress(JsonNode? Value) : Step;

    /// <summary>The Plan succeeded with this result.</summary>
    public sealed record Done(JsonNode? Result) : Step;

    /// <summary>The Plan failed with this error.</summary>
    public sealed record Fail(ErrorBody Error) : Step;

    public static readonly Step NextFrame = new Frames(1);
    public static readonly Step EndOfFrameStep = new EndOfFrame();
}

/// <summary>
/// Thrown inside a Plan (or by GatedWorld) to end the Plan with an envelope error. The PlanRunner
/// turns it into the Plan's outcome; any other exception becomes <c>game_exception</c>.
/// </summary>
public sealed class PlanFailedException : Exception
{
    public ErrorBody Error { get; }

    public PlanFailedException(ErrorBody error) : base(error.Message) => Error = error;

    public PlanFailedException(string code, string message, JsonObject? details = null, bool retryable = false)
        : this(new ErrorBody(code, message, retryable, details)) { }
}

/// <summary>A mutable slot an iterator helper fills for its caller (C# iterators cannot have out parameters).</summary>
public sealed class Ref<T>
{
    public T? Value { get; set; }
}

/// <summary>Builders for the envelope errors Plans raise most.</summary>
public static class Errors
{
    public static PlanFailedException Rejected(string reason, string message, JsonObject? extra = null)
    {
        var details = extra ?? new JsonObject();
        details["reason"] = reason;
        return new PlanFailedException(ErrorCodes.RejectedByGame, message, details);
    }

    /// <summary>
    /// A refusal the Plan makes itself, before anything reaches the game (the arguments do not fit
    /// what the game reported). Same code as <see cref="Rejected"/>, with <c>refusedBy: "mod"</c>.
    /// </summary>
    public static PlanFailedException RefusedByMod(string reason, string message, JsonObject? extra = null)
    {
        var e = Rejected(reason, message, extra);
        e.Error.Details!["refusedBy"] = "mod";
        return e;
    }

    public static PlanFailedException UnknownName(string kind, string input, IEnumerable<string> suggestions)
    {
        var arr = new JsonArray();
        foreach (var s in suggestions) arr.Add(s);
        return new PlanFailedException(ErrorCodes.UnknownName,
            $"No {kind} matches \"{input}\".",
            new JsonObject { ["kind"] = kind, ["input"] = input, ["suggestions"] = arr });
    }

    public static PlanFailedException WrongScreen(IEnumerable<string> expected, string actual, string? suggest)
    {
        var arr = new JsonArray();
        foreach (var s in expected) arr.Add(s);
        return new PlanFailedException(ErrorCodes.WrongScreen,
            $"This needs the {string.Join(" or ", expected)} Screen; the game is on {actual}.",
            new JsonObject { ["expected"] = arr, ["actual"] = actual, ["suggest"] = suggest });
    }

    public static PlanFailedException UnexpectedPopup(PopupView popup)
    {
        var buttons = new JsonArray();
        foreach (var b in popup.Buttons) buttons.Add(b);
        var details = new JsonObject { ["title"] = popup.Title, ["body"] = popup.Body, ["buttons"] = buttons };
        if (UiPaths.IsAccountDecision(popup)) details["accountDecision"] = true;
        return new PlanFailedException(ErrorCodes.UnexpectedPopup,
            $"A popup is open that this did not open: \"{popup.Title}\". It is never dismissed automatically.",
            details);
    }

    /// <summary>A capability this needs is degraded in this game build (Probe).</summary>
    public static ErrorBody Unsupported(string capability, Capabilities caps)
    {
        var reason = caps.Entries.TryGetValue(capability, out var s) ? s.DegradedReason : null;
        return new ErrorBody(ErrorCodes.Unsupported,
            $"This game build does not support {capability}: {reason}", false,
            new JsonObject { ["capability"] = capability, ["reason"] = reason });
    }

    /// <summary>press_popup on an account-decision popup without <c>userDecision: true</c>.</summary>
    public static PlanFailedException AccountDecisionRequired(PopupView popup)
    {
        var buttons = new JsonArray();
        foreach (var b in popup.Buttons) buttons.Add(b);
        return new PlanFailedException(ErrorCodes.ConfirmationRequired,
            $"\"{popup.Title}\" is a decision about the player's account. Ask the user which button to press ({string.Join(", ", popup.Buttons)}), then call again with that button and userDecision: true. Nothing was pressed.",
            new JsonObject { ["title"] = popup.Title, ["buttons"] = buttons, ["reason"] = "account_decision" });
    }
}
