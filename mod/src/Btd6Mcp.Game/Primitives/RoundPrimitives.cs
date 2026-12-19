using System.Collections.Generic;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts.Simulation;
using Il2CppAssets.Scripts.Unity.Bridge;

namespace Btd6Mcp.Game.World;

/// <summary>
/// StartRound, SetFastForward and SetAutoStart: the play button, the fast-forward toggle and the
/// auto-start toggle (research §3.4): <c>bridge.StartRound()</c>, the static
/// <c>TimeManager.FastForwardActive</c> and <c>bridge.SetAutoPlay(bool)</c>.
/// </summary>
public sealed partial class GameWorld
{
    private static IEnumerable<CapabilitySpec> RoundNeeds()
    {
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.StartRound)),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.StartRound), 0),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.AreRoundsActive), 0));
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.SetFastForward)),
            Need.OfStatic(typeof(TimeManager), nameof(TimeManager.FastForwardActive)));
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.SetAutoStart)),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.SetAutoPlay), 1));
    }

    private Receipt StartRound()
    {
        var bridge = GameAccess.RequireBridge();
        if (bridge.AreRoundsActive()) return _receipts.Rejected(Frame, RejectionReasons.NotReady, "a Round is already running");
        var receipt = _receipts.Open(Frame, AfterDrain(() => GameAccess.Bridge?.AreRoundsActive() == true, RejectionReasons.NotReady));
        bridge.StartRound();
        return receipt;
    }

    private Receipt SetFastForward(Primitive.SetFastForward p)
    {
        GameAccess.RequireBridge();
        TimeManager.FastForwardActive = p.On;
        return _receipts.Accepted(Frame);
    }

    private Receipt SetAutoStart(Primitive.SetAutoStart p)
    {
        var bridge = GameAccess.RequireBridge();
        // Accepted once the input is applied. Whether board.autoStart (read from the Profile's
        // in-game settings) follows the bridge's toggle is checked in live conformance.
        var receipt = _receipts.Open(Frame, AfterDrain());
        bridge.SetAutoPlay(p.On);
        return receipt;
    }
}
