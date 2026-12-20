using System;
using System.Collections.Generic;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts.Simulation.Towers.Behaviors.Abilities.Behaviors;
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
/// Members read statically from the 58.2 interop and run live with Overclock (research 07): the
/// press with no Tower selected, a click on empty grass keeping the mode open until the Plan
/// cancels it, the click on a Tower, and the target read back from
/// <c>TapTowerAbilityBehavior.selectedTower</c>.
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
            Need.Of<AbilityToSimulation>(nameof(AbilityToSimulation.IsActive)),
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
            Need.Unmapped(AbilityTargets.PositionUnverified)));
        yield return Spec(CapabilityNames.PrimeAbility(AbilityTargets.Other),
            Need.Unmapped(AbilityTargets.OtherUnmapped));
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
        CloseForeignCustomMode(im);
        if (InAnyPrime(im)) return _receipts.Rejected(Frame, RejectionReasons.Other, "something is already primed; CancelPrime first");

        var target = AbilityTargetOf(AbilityInputClass(alty));
        if (target == AbilityTargets.None)
            return _receipts.Rejected(Frame, RejectionReasons.Other, "this Ability takes no target; use ActivateAbility");
        if (target != p.Target)
            return _receipts.Rejected(Frame, RejectionReasons.UiChanged, $"the Ability's target is {target}, not {p.Target}");
        // For the message only: the game's own button checks these again (CheckAndActivateAbility
        // returns at once unless IsReady and not IsActive).
        if (alty.IsActive) return _receipts.Rejected(Frame, RejectionReasons.NotReady, "the Ability is still active");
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

        var before = im.customInput?.Pointer ?? IntPtr.Zero;
        button.CheckAndActivateAbility(alty, im);
        // PrimeCustomInput sets a new customInput synchronously; none means the button said no for
        // a reason the checks above did not see (its static guard, or CanUseAbility's message).
        if (im.customInput == null || im.customInput.Pointer == before)
            return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "the Ability's button did not open its targeting mode");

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
            // A click where no Tower is: the mode stays open, as for any invalid target.
            if (target == null)
                return _receipts.Rejected(Frame, RejectionReasons.InvalidTarget, "no Tower with id " + onTower);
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
        // Frames while a popup or the Level-up Overlay pauses the Match do not count: the queued
        // ApplyCustomInputData runs only once the Match goes on.
        long paused = 0;
        return _receipts.Open(Frame, (pending, frames) =>
        {
            if (!AbilityReady(towerId, abilityId))
            {
                _primed = null;
                // The Tower the game's own selection made the target, read back; never the one asked for.
                return pending with { Status = ReceiptStatus.Accepted, TowerId = SelectedTargetOf(towerId, abilityId) };
            }
            if (TopPopupObject() != null) paused++;
            if (frames - paused <= PrimeFrames) return null;
            _primed = null;
            return pending with
            {
                Status = ReceiptStatus.Rejected, Reason = RejectionReasons.Other,
                Raw = "the targeting mode closed but the Ability did not activate",
            };
        });
    }

    /// <summary>
    /// The Tower a Tower-target Ability was used on, as the sim holds it after the click:
    /// <c>TapTowerAbilityBehavior.selectedTower</c> (Overclock, Ultraboost) of the Ability's own
    /// behaviour, reached through <c>Ability.createdBehaviors</c>. Null when there is none or anything
    /// fails. Proven live (58.2): Overclock's behaviour is there with <c>selectedTower</c> set to the
    /// Tower clicked, and that Tower is then <c>mutatedWith</c> "Overclock". Behaviour types have no
    /// factory of their own (<c>RootObjectTypeInfoNoFactory</c>, static read), so
    /// <c>Simulation.factory.Get&lt;TapTowerAbilityBehavior&gt;()</c> returned empty, and asking the
    /// factory for a behaviour type preceded two game crashes.
    /// </summary>
    private static int? SelectedTargetOf(int towerId, string abilityId)
    {
        try
        {
            var bridge = GameAccess.Bridge;
            var tts = bridge == null ? null : GameAccess.FindTower(bridge, towerId);
            if (tts?.Abilities == null) return null;
            AbilityToSimulation? alty = null;
            foreach (var a in tts.Abilities.ToList())
                if (a != null && AbilityIdOf(a) == abilityId)
                {
                    alty = a;
                    break;
                }
            var created = alty?.ability?.createdBehaviors;
            if (created == null) return null;
            foreach (var b in created.ToList())
                if (b?.TryCast<TapTowerAbilityBehavior>() is { } tap)
                    return tap.selectedTower == null ? null : tap.selectedTower.Id.Id;
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
