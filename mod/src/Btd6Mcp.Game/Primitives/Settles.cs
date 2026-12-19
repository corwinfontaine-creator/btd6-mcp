using System;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Game.World;

/// <summary>
/// Settle checks shared by primitives without a game callback. Bridge inputs are queued
/// (research §3.3): an input has been applied once <c>bridge.actions</c> has drained, at the
/// earliest one frame after it was issued.
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>Default frames to wait for a queued input to show its effect.</summary>
    private const long SettleFrames = 120;

    /// <summary>
    /// Wait until the bridge's action queue has drained, then ask <paramref name="check"/>: true
    /// accepts, false keeps waiting until <paramref name="timeoutFrames"/>, then rejects with
    /// <paramref name="timeoutReason"/>. A null check accepts as soon as the queue drains.
    /// </summary>
    private static ReceiptBook.Settle AfterDrain(Func<bool>? check = null, string timeoutReason = RejectionReasons.Other,
        long timeoutFrames = SettleFrames, string? timeoutRaw = null) =>
        (pending, frames) =>
        {
            var bridge = GameAccess.Bridge;
            if (bridge == null)
                return pending with { Status = ReceiptStatus.Rejected, Reason = RejectionReasons.Other, Raw = "the Match ended" };
            var drained = frames >= 1 && (bridge.actions == null || bridge.actions.Count == 0);
            if (drained && (check == null || check()))
                return pending with { Status = ReceiptStatus.Accepted };
            return frames > timeoutFrames
                ? pending with { Status = ReceiptStatus.Rejected, Reason = timeoutReason, Raw = timeoutRaw ?? "no effect seen" }
                : null;
        };

    /// <summary>Settle from the game's own <c>Action&lt;bool&gt;</c> callback.</summary>
    private ReceiptBook.Settle FromCallback(CallbackState state, string what, long timeoutFrames = PlaceCallbackFrames) =>
        (pending, frames) =>
        {
            if (state.Ok == true) return pending with { Status = ReceiptStatus.Accepted };
            if (state.Ok == false)
                return pending with { Status = ReceiptStatus.Rejected, Reason = state.Reason, Raw = what + " callback false" };
            return frames > timeoutFrames
                ? pending with { Status = ReceiptStatus.Rejected, Reason = RejectionReasons.Other, Raw = "no callback from " + what }
                : null;
        };

    /// <summary>A managed callback that records the game's answer into <paramref name="state"/>.</summary>
    private Action<bool> Record(CallbackState state, Func<string>? reasonIfFalse = null) => ok =>
    {
        state.Ok = ok;
        state.AtFrame = Frame;
        if (!ok && reasonIfFalse != null) state.Reason = reasonIfFalse();
    };
}
