using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Plans;
using Btd6Mcp.Core.Ports;

namespace Btd6Mcp.Core.Gate;

public enum GateDecision { Allow, Refuse }

/// <summary>
/// ADR 0005: Reads and Waits always pass; Actions and Purchases are refused when the Mode is a
/// Flaggable Mode (Mod Helper's <c>CanGetFlagged()</c>), and nowhere else.
/// </summary>
public static class ActionGate
{
    public static GateDecision Decide(PlanKind kind, ModeFacts? mode) =>
        kind is PlanKind.Read or PlanKind.Wait || mode is not { Flaggable: true }
            ? GateDecision.Allow
            : GateDecision.Refuse;

    public static ErrorBody Refusal(ModeFacts? mode) => new(
        ErrorCodes.RefusedFlaggableMode,
        "Refused: this is a Flaggable Mode, where Ninja Kiwi flags accounts that use a modded client. Only reads are allowed here.",
        Retryable: false,
        Details: new JsonObject { ["mode"] = mode?.Mode, ["readsAllowed"] = true });
}

/// <summary>
/// Decorates the game seam so that the screen lens is read again before EVERY action primitive,
/// and the primitive is refused (with <see cref="ErrorCodes.RefusedFlaggableMode"/>) when the
/// Screen is in a Flaggable Mode. No Plan can forget the gate (design §1.1).
/// </summary>
public sealed class GatedWorld : IGameWorld
{
    private static readonly LensSet ScreenOnly = new(new[] { Lenses.Screen });
    private readonly IGameWorld _inner;

    public GatedWorld(IGameWorld inner) => _inner = inner;

    public Observation Observe(LensSet lenses) => _inner.Observe(lenses);

    public Receipt Actuate(Primitive primitive)
    {
        if (primitive.IsAction)
        {
            var mode = _inner.Observe(ScreenOnly).Screen.Mode;
            if (ActionGate.Decide(PlanKind.Action, mode) == GateDecision.Refuse)
                throw new PlanFailedException(ActionGate.Refusal(mode));
        }
        return _inner.Actuate(primitive);
    }

    public Capabilities Probe() => _inner.Probe();
}
