using System.Collections.Generic;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts.Unity.Bridge;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.TowerSelectionMenu;
using UnityEngine;

namespace Btd6Mcp.Game.World;

/// <summary>
/// Abilities that need an Ability Target, the way a player uses them (ADR 0004): the press goes
/// through the Ability's own button (<c>AbilityButton.CheckAndActivateAbility</c>), which opens the
/// game's targeting input mode (<c>InputManager.PrimeCustomInput</c>); the click is
/// <see cref="Primitive.Commit"/>, which runs the custom-mode part of <c>InputManager.CursorUp</c>
/// with the cursor on the target. The game makes every check: valid targets, the Paragon rule,
/// <c>CanUseAbility</c>, <c>IsReady</c> and the cooldown. The mod never builds the Ability's target
/// data itself (banned in <c>check-banned-calls.sh</c>): only the game's own mode does.
///
/// Members read statically from the 58.2 interop (research 07). Not yet run live: the
/// <c>AbilityButton</c> instance with no Tower selected, <c>CheckPrimes</c> entering the mode with no
/// Tower selected, and <c>customInput</c> being null once the mode exits.
/// </summary>
public sealed partial class GameWorld
{
    /// <summary><see cref="PrimeInfo.Kind"/> of a primed Ability (not a wire value).</summary>
    private const string AbilityPrime = "ability";

    private static IEnumerable<CapabilitySpec> AbilityTargetNeeds()
    {
        var mode = new[]
        {
            Need.Of<AbilityToSimulation>(nameof(AbilityToSimulation.GetCustomInputClass), 1),
            Need.Of<AbilityButton>(nameof(AbilityButton.CheckAndActivateAbility), 2),
            Need.Of<InGame>(nameof(InGame.InputManagers)),
            Need.Of<InputManager>(nameof(InputManager.inCustomMode)),
            Need.Of<InputManager>(nameof(InputManager.customInput)),
            Need.Of<InputManager>(nameof(InputManager.cursorPositionWorld)),
            Need.Of<InputManager>(nameof(InputManager.ExitCustomMode), 0),
            Need.Of<CustomInput>(nameof(CustomInput.CursorUp), 2),
            Need.Of<CustomInput>(nameof(CustomInput.IsPositionValid), 2),
            Need.Of<CustomInput>(nameof(CustomInput.OnValidPositionCursorUp), 2),
            Need.Of<CustomInput>(nameof(CustomInput.OnInvalidPositionCursorUp), 2),
        };
        yield return Spec(CapabilityNames.PrimeAbility(AbilityTargets.Tower), mode);
        yield return Spec(CapabilityNames.PrimeAbility(AbilityTargets.Position), Concat(mode,
            Need.Unmapped("position Ability Targets (Darkshift, Mega Mine, Spirit Walk) commit through the same CursorUp but have not run live; research 07")));
        yield return Spec(CapabilityNames.PrimeAbility(AbilityTargets.Other),
            Need.Unmapped("tower-then-position and multi-point Ability Targets (RedeployInput, AmbushTechInput, SelectMultiPointInput, ParagonCarpetBombSelectMultiPoint, unknown classes) are not mapped"));
    }

    /// <summary>
    /// The press: the Ability's own button handler, which opens its targeting mode. Accepted once
    /// the game is in that mode (<c>CheckPrimes</c> enters it on the next <c>Update</c>).
    /// </summary>
    private Receipt PrimeAbility(Primitive.PrimeAbility p)
    {
        var bridge = GameAccess.RequireBridge();
        var tts = TowerOrNull(bridge, p.TowerId);
        if (tts == null) return NoTower(p.TowerId);
        var alty = FindAbility(tts, p.Ability);
        if (alty == null) return _receipts.Rejected(Frame, RejectionReasons.Other, "no Ability " + p.Ability + " on this Tower");

        var im = RequireInput();
        if (InAnyPrime(im)) return _receipts.Rejected(Frame, RejectionReasons.Other, "something is already primed; CancelPrime first");

        var target = AbilityTargetOf(AbilityInputClass(alty));
        if (target == AbilityTargets.None)
            return _receipts.Rejected(Frame, RejectionReasons.Other, "this Ability takes no target; use ActivateAbility");
        if (target != p.Target)
            return _receipts.Rejected(Frame, RejectionReasons.UiChanged, $"the Ability's target is {target}, not {p.Target}");
        // For the message only: the game's own button checks both again.
        if (!alty.IsReady || !alty.CanUseAbility()) return _receipts.Rejected(Frame, RejectionReasons.NotReady);

        // Any AbilityButton will do: on its targeted branch CheckAndActivateAbility reads only its
        // arguments (UNVERIFIED live). Pooled bottom-row StackedAbilityButtons count too.
        AbilityButton? button = null;
        foreach (var b in Resources.FindObjectsOfTypeAll<AbilityButton>())
            if (b != null)
            {
                button = b;
                break;
            }
        if (button == null) return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "no Ability button found");

        button.CheckAndActivateAbility(alty, im);
        // PrimeCustomInput sets customInput synchronously; none means the game said no.
        if (im.customInput == null)
            return _receipts.Rejected(Frame, RejectionReasons.NotReady, "the game did not open its targeting mode");

        _primed = new PrimeInfo(AbilityPrime, AbilityIdOf(alty)) { TowerId = p.TowerId };
        return _receipts.Open(Frame, UntilPrimed(m => m.inCustomMode));
    }

    /// <summary>
    /// The click on the Ability Target: what <c>InputManager.CursorUp</c> does in custom mode, with
    /// the cursor at the target (the real pointer is never read). Refused <c>invalid_target</c> at
    /// once when the game kept its mode open; accepted once the Ability's cooldown started.
    /// </summary>
    private Receipt CommitAbility(UnityToSimulation bridge, InputManager im, Primitive.Commit p, PrimeInfo primed)
    {
        if (!im.inCustomMode || im.customInput == null)
            return _receipts.Rejected(Frame, RejectionReasons.Other, "the Ability's targeting mode is not open");

        var at = p.At;
        if (p.OnTower is int onTower)
        {
            var target = GameAccess.FindTower(bridge, onTower);
            if (target == null) return NoTower(onTower);
            at = GameAccess.PositionOf(target);
        }

        var pos = GameAccess.ToVector(at);
        im.cursorPositionWorld = pos;
        var ci = im.customInput;
        ci.CursorUp(pos, true);
        // The game's own second half of CursorUp, with its own condition.
        if (im.customInput != null)
        {
            if (ci.IsPositionValid(pos, true)) ci.OnValidPositionCursorUp(pos, true);
            else ci.OnInvalidPositionCursorUp(pos, true);
        }

        if (im.inCustomMode)
            return _receipts.Rejected(Frame, RejectionReasons.InvalidTarget, "the game kept its targeting mode open (not a valid target)");

        var towerId = primed.TowerId ?? -1;
        var abilityId = primed.Item;
        var targetId = p.OnTower;
        return _receipts.Open(Frame, (pending, frames) =>
        {
            if (!AbilityReady(towerId, abilityId))
            {
                _primed = null;
                return pending with { Status = ReceiptStatus.Accepted, TowerId = targetId };
            }
            if (frames <= PrimeFrames) return null;
            _primed = null;
            return pending with
            {
                Status = ReceiptStatus.Rejected, Reason = RejectionReasons.Other,
                Raw = "the targeting mode closed but the Ability did not activate",
            };
        });
    }
}
