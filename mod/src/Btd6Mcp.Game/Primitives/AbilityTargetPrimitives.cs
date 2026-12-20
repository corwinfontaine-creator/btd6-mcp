using System;
using System.Collections.Generic;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts.Simulation.Towers.Behaviors.Abilities.Behaviors;
using Il2CppAssets.Scripts.Unity.Bridge;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.TowerSelectionMenu;
using UnityEngine;
using UVector2 = UnityEngine.Vector2;

namespace Btd6Mcp.Game.World;

/// <summary>
/// Abilities that need an Ability Target, the way a player uses them (ADR 0004): the press goes
/// through the Ability's own button (<c>AbilityButton.CheckAndActivateAbility</c>), which opens the
/// game's targeting input mode (<c>InputManager.PrimeCustomInput</c>); the pick is
/// <see cref="Primitive.Commit"/>, which makes the cursor events the game's own input class commits
/// on (<see cref="AbilityInputs"/>, research 09 §3), with the cursor at the target (the real pointer
/// is never read):
/// <list type="bullet">
/// <item>a click: the custom-mode part of <c>InputManager.CursorUp</c> (Overclock; live, research 07);</item>
/// <item>a press: <c>CustomInput.CursorDown</c> on the Tower (Door Gunner);</item>
/// <item>the Placement Ghost: the click, then <c>InputManager.TryPlace</c> with the ghost at the
/// target (Darkshift, Mega Mine, Deploy);</item>
/// <item>Redeploy: <c>CursorDown</c> on the Tower, <c>CustomInput.Update</c> at the drop point (which
/// opens the ghost once the pointer is far enough away), then the placement commit.</item>
/// </list>
/// The game makes every check: valid targets, the Paragon rule, placement and range rules,
/// <c>CanUseAbility</c>, <c>IsReady</c> and the cooldown. The mod never builds the Ability's target
/// data itself (banned in <c>check-banned-calls.sh</c>): only the game's own input class does, in
/// its own <c>TowerPlacementSuccess</c> or <c>CursorUp</c>/<c>CursorDown</c>. Only the click on a
/// Tower has run live; the rest stay degraded (<see cref="AbilityInputs.Unproven"/>).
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
        var place = Concat(mode,
            Need.Of<InputManager>(nameof(InputManager.inPlacementMode)),
            Need.Of<InputManager>(nameof(InputManager.entityPositionWorld)),
            Need.Of<InputManager>(nameof(InputManager.lastValidPosition)),
            Need.Of<InputManager>(nameof(InputManager.TryPlace), 0),
            Need.Of<InputManager>(nameof(InputManager.ExitPlacementMode), 0));
        var press = Need.Of<CustomInput>(nameof(CustomInput.CursorDown), 2);
        var pickThenPlace = Concat(place, press, Need.Of<CustomInput>(nameof(CustomInput.Update), 3));
        // One capability per input class (AbilityInputs.CapabilityOf), with the members its gesture needs.
        foreach (var (inputClass, input) in AbilityInputs.Known)
        {
            var needs = input.Gesture switch
            {
                AbilityGestures.Click => mode,
                AbilityGestures.Press => Concat(mode, press),
                AbilityGestures.Place => place,
                AbilityGestures.PressThenPlace => pickThenPlace,
                _ => null,
            };
            if (needs != null) yield return Proven(inputClass, needs);
        }
        yield return Spec(CapabilityNames.PrimeAbility(AbilityTargets.Other), Need.Unmapped(AbilityTargets.OtherUnmapped));
    }

    /// <summary>
    /// The capability of one input class, whose members are checked as usual, and that stays
    /// degraded while <see cref="AbilityInputs.Unproven"/> lists the class: the one place a live
    /// proof flips it on. With <see cref="TryUnproven"/> set, the live conformance run may try it.
    /// </summary>
    private static CapabilitySpec Proven(string inputClass, Need[] needs)
    {
        var name = AbilityInputs.CapabilityOf(inputClass);
        return !TryUnproven && AbilityInputs.Unproven.TryGetValue(inputClass, out var why)
            ? Spec(name, Concat(needs, Need.Unmapped(why)))
            : Spec(name, needs);
    }

    /// <summary>The file in the mod's UserData folder that turns on <see cref="TryUnproven"/>.</summary>
    public const string TryUnprovenFile = "try-unproven";

    /// <summary>
    /// For the live conformance run only (<c>pnpm conformance:live targets</c> and <c>powers</c>): the
    /// Ability Targets and Power input classes that are built but not proven live are not degraded,
    /// so the run can prove them. Set at start
    /// when <c>&lt;game&gt;/UserData/btd6-mcp/try-unproven</c> exists. They still go only through the
    /// game's own input classes (the Player Path); what is unproven is whether they commit.
    /// Reported in <c>hello.tryUnproven</c>, so get_status says why they read ok.
    /// </summary>
    public static bool TryUnproven { get; set; }

    /// <summary>
    /// The press: the Ability's own button handler, which opens its targeting mode. Accepted once
    /// the game is in that mode (<c>CheckPrimes</c> enters it on the next <c>Update</c>); for the
    /// Placement Ghost, once the input's own <c>Update</c> has opened placement mode too.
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

        var inputClass = AbilityInputClass(alty);
        var target = AbilityInputs.TargetOf(inputClass);
        if (target == AbilityTargets.None)
            return _receipts.Rejected(Frame, RejectionReasons.Other, "this Ability takes no target; use ActivateAbility");
        if (target != p.Target)
            return _receipts.Rejected(Frame, RejectionReasons.UiChanged, $"the Ability's target is {target}, not {p.Target}");
        var capability = AbilityInputs.CapabilityOf(inputClass);
        if (!_capabilities.IsOk(capability))
        {
            _capabilities.Entries.TryGetValue(capability, out var status);
            return _receipts.Rejected(Frame, RejectionReasons.Other, "unsupported: " + (status?.DegradedReason ?? capability));
        }
        var gesture = inputClass != null && AbilityInputs.Known.TryGetValue(inputClass, out var known) ? known.Gesture : null;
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

        _primed = new PrimeInfo(AbilityPrime, AbilityIdOf(alty)) { TowerId = p.TowerId, Gesture = gesture, InputClass = inputClass };
        // The placement family opens the ghost in its own Update, the frame the mode opens
        // (research 09 §3.1); a commit before that would have no ghost to place.
        return gesture == AbilityGestures.Place
            ? _receipts.Open(Frame, UntilPrimed(m => m.inCustomMode && m.inPlacementMode))
            : _receipts.Open(Frame, UntilPrimed(m => m.inCustomMode));
    }

    /// <summary>
    /// The pick of the Ability Target, made the way the Ability's input class commits it. Refused
    /// <c>invalid_target</c> at once when the game kept its mode open; accepted once the Ability's
    /// cooldown started, with the target read back.
    /// </summary>
    private Receipt CommitAbility(UnityToSimulation bridge, InputManager im, Primitive.Commit p, PrimeInfo primed)
    {
        if (!im.inCustomMode || im.customInput == null)
            return _receipts.Rejected(Frame, RejectionReasons.Other, "the Ability's targeting mode is not open");
        var refused = primed.Gesture switch
        {
            AbilityGestures.Press => PressOnTower(bridge, im, p),
            AbilityGestures.Place => PlaceGhost(im, p.At),
            AbilityGestures.PressThenPlace => PickThenPlace(bridge, im, p),
            _ => Click(bridge, im, p),
        };
        return refused ?? AwaitActivation(primed);
    }

    /// <summary>
    /// Puts the cursor where the pick lands: on the named Tower (<c>onTower</c>), else at the point.
    /// Null with the refusal when no Tower has that id: a click where no Tower is leaves the mode
    /// open, as for any invalid target.
    /// </summary>
    private (UVector2 Pos, Receipt? Refused) AimCursor(UnityToSimulation bridge, InputManager im, int? onTower, WorldPosition point)
    {
        var at = point;
        if (onTower is int id)
        {
            var target = GameAccess.FindTower(bridge, id);
            if (target == null) return (default, _receipts.Rejected(Frame, RejectionReasons.InvalidTarget, "no Tower with id " + id));
            at = GameAccess.PositionOf(target);
        }
        var pos = GameAccess.ToVector(at);
        im.cursorPositionWorld = pos;
        return (pos, null);
    }

    /// <summary>A click (<c>CursorUp</c>) on a Tower or at a point. Null once the game closed its mode.</summary>
    private Receipt? Click(UnityToSimulation bridge, InputManager im, Primitive.Commit p)
    {
        var (pos, refused) = AimCursor(bridge, im, p.OnTower, p.At);
        if (refused != null) return refused;
        var ci = im.customInput;
        ci.CursorUp(pos, true);
        // The game's own second half of CursorUp, with its own condition.
        if (im.customInput != null)
        {
            if (ci.IsPositionValid(pos, true)) ci.OnValidPositionCursorUp(pos, true);
            else ci.OnInvalidPositionCursorUp(pos, true);
        }

        return im.inCustomMode
            ? _receipts.Rejected(Frame, RejectionReasons.InvalidTarget, "the game kept its targeting mode open (not a valid target)")
            : null;
    }

    /// <summary>
    /// A press (<c>CursorDown</c>) on the Tower: <c>DoorGunnerInput</c> commits there, with no
    /// release step (research 09 §3.7). Null once the game closed its mode.
    /// </summary>
    private Receipt? PressOnTower(UnityToSimulation bridge, InputManager im, Primitive.Commit p)
    {
        var (pos, refused) = AimCursor(bridge, im, p.OnTower, p.At);
        if (refused != null) return refused;
        im.customInput.CursorDown(pos, true);
        return im.inCustomMode
            ? _receipts.Rejected(Frame, RejectionReasons.InvalidTarget, "the game kept its targeting mode open (not a Tower it may pick up)")
            : null;
    }

    /// <summary>
    /// The click on the Placement Ghost at <paramref name="at"/>, as <c>InputManager.CursorUp</c>
    /// does in custom and placement mode (research 09 §2): the input's own <c>CursorUp</c> and
    /// <c>IsPositionValid</c> first (a refusal there ends the click), then <c>TryPlace</c>. The ghost
    /// is put at the target first: <c>TryPlace</c> places at <c>entityPositionWorld</c>, not the
    /// cursor, and would snap to <c>lastValidPosition</c> (filled from the real pointer) when that is
    /// set, so it is cleared. Null once the game closed its custom mode (research 09 §5.2 step 5):
    /// <c>TryPlace</c> leaves placement mode open after a success in multi-placement or when
    /// <c>cursorMode</c> is 2 or 3 (nudge, drop-and-lock; research 09 §2), so a placement mode still
    /// open then is closed here, the way the game closes it after any other success.
    /// </summary>
    private Receipt? PlaceGhost(InputManager im, WorldPosition at)
    {
        if (!im.inPlacementMode)
            return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "the game did not open its Placement Ghost for this Ability");
        var pos = GameAccess.ToVector(at);
        var ci = im.customInput;
        im.cursorPositionWorld = pos;
        im.entityPositionWorld = pos;
        ci.CursorUp(pos, true);
        if (im.customInput != null)
        {
            if (!ci.IsPositionValid(pos, true))
            {
                ci.OnInvalidPositionCursorUp(pos, true);
                return _receipts.Rejected(Frame, RejectionReasons.InvalidTarget, "the game refused this point (out of range or not a valid spot)");
            }
            ci.OnValidPositionCursorUp(pos, true);
        }
        if (im.inPlacementMode) PlaceGhostAt(im, pos);
        if (im.inCustomMode)
            return _receipts.Rejected(Frame, RejectionReasons.InvalidTarget, "the game would not place there (its placement rules refused the point)");
        if (im.inPlacementMode) im.ExitPlacementMode();
        return null;
    }

    /// <summary>
    /// The placement half of the click on the Placement Ghost, shared by the placement-family
    /// Ability Targets, the Powers placed like a Tower, Insta Monkeys and Geraldo shop items
    /// (research 10 §2.3): <c>TryPlace</c> places at <c>entityPositionWorld</c>, not the cursor, and
    /// snaps to <c>lastValidPosition</c> (filled from the real pointer) when that is set, so the ghost
    /// is put at the target and the snap cleared first. The game makes every check and every
    /// callback; nothing else is called. The cursor is the caller's to set, so the Ability path
    /// stays the one proven live (research 07: it sets <c>cursorPositionWorld</c> once, before the
    /// input's own <c>CursorUp</c>).
    /// </summary>
    private static void PlaceGhostAt(InputManager im, UVector2 pos)
    {
        im.entityPositionWorld = pos;
        im.lastValidPosition = new Il2CppSystem.Nullable<UVector2>();
        im.TryPlace();
    }

    /// <summary>
    /// Redeploy's gesture (research 09 §3.6): the press on the Tower (<c>CursorDown</c> picks it if
    /// it is in <c>validTowerIds</c>), the pointer moved to the drop point (the input's own
    /// <c>Update</c> opens the Placement Ghost once it is <c>distToInitiatePlacement</c> away), then
    /// the click on the ghost there. Null once the game closed both modes.
    /// </summary>
    private Receipt? PickThenPlace(UnityToSimulation bridge, InputManager im, Primitive.Commit p)
    {
        if (p.OnTower is not int onTower)
            return _receipts.Rejected(Frame, RejectionReasons.Other, "this Ability needs a Tower then a position");
        var (from, refused) = AimCursor(bridge, im, onTower, p.At);
        if (refused != null) return refused;
        im.customInput.CursorDown(from, true);
        var drop = GameAccess.ToVector(p.At);
        im.cursorPositionWorld = drop;
        // UNVERIFIED: the Unity world point only places the input's images; the distance gate reads
        // the board point (research 09 §3.6).
        im.customInput?.Update(new Vector3(drop.x, 0, drop.y), drop, true);
        if (!im.inPlacementMode)
            return _receipts.Rejected(Frame, RejectionReasons.InvalidTarget,
                "the game did not pick up Tower #" + onTower + " (not a Tower it may move, or the drop point is too close to it)");
        return PlaceGhost(im, p.At);
    }

    /// <summary>
    /// How long Darkshift may take, once its cooldown started, to move its Tower (it waits
    /// <c>towerSpawnDelayFrames</c>, research 09 §3.1) before its point is reported unconfirmed.
    /// </summary>
    private const long DarkshiftSettleFrames = 60;

    /// <summary>
    /// Accepted once the Ability's cooldown started, with what the sim recorded as its target read
    /// back; refused when the mode closed but the Ability never activated. Darkshift is accepted
    /// only once its Tower stands at <c>teleportPos</c>: <c>EndDarkshift</c> checks
    /// <c>Map.CanPlace</c> again and, when that fails, leaves the Tower where it was (research 09
    /// §3.1). If it has not moved within <see cref="DarkshiftSettleFrames"/>, the receipt names no
    /// point, so the result says <c>readBack: false</c>.
    /// </summary>
    private Receipt AwaitActivation(PrimeInfo primed)
    {
        var towerId = primed.TowerId ?? -1;
        var abilityId = primed.Item;
        var darkshift = primed.InputClass == "RepositionTowerInput";
        // Frames while a popup or the Level-up Overlay pauses the Match do not count: the queued
        // ApplyCustomInputData runs only once the Match goes on.
        long paused = 0;
        long? activatedAt = null;
        return _receipts.Open(Frame, (pending, frames) =>
        {
            if (TopPopupObject() != null) paused++;
            if (activatedAt is long since)
            {
                var (_, shiftTo) = RecordedTargetOf(towerId, abilityId);
                if (shiftTo != null && OwnerStandsAt(towerId, shiftTo))
                    return pending with { Status = ReceiptStatus.Accepted, At = shiftTo };
                if (frames - paused - since <= DarkshiftSettleFrames) return null;
                return pending with
                {
                    Status = ReceiptStatus.Accepted,
                    Raw = "Darkshift started, but its Tower had not moved to the point; the game may have refused it at the end",
                };
            }
            if (!AbilityReady(towerId, abilityId))
            {
                _primed = null;
                if (darkshift)
                {
                    activatedAt = frames - paused;
                    return null;
                }
                // The target the game's own input made, read back; never the one asked for.
                var (tower, at) = RecordedTargetOf(towerId, abilityId);
                return pending with { Status = ReceiptStatus.Accepted, TowerId = tower, At = at };
            }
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
    /// What the sim holds as the Ability's target after the pick, read from the Ability's own
    /// behaviours (<c>Ability.createdBehaviors</c>): <c>TapTowerAbilityBehavior.selectedTower</c>
    /// (Overclock, Ultraboost; proven live, 58.2), <c>DoorGunner.targetTower</c>,
    /// <c>Redeploy.targetTower</c> and its <c>rData.vector2Value</c>, <c>Darkshift.teleportPos</c>,
    /// and the <c>rData.vector2Value</c> of <c>PlaceProjectileAt</c> and <c>Deploy</c> (research 09
    /// §3; UNVERIFIED live except Overclock's). Nulls when there is none or anything fails.
    /// Behaviour types have no factory of their own (<c>RootObjectTypeInfoNoFactory</c>, static
    /// read), so <c>Simulation.factory.Get&lt;TapTowerAbilityBehavior&gt;()</c> returned empty, and
    /// asking the factory for a behaviour type preceded two game crashes: never use it.
    /// </summary>
    private static (int? Tower, WorldPosition? At) RecordedTargetOf(int towerId, string abilityId)
    {
        try
        {
            var bridge = GameAccess.Bridge;
            var tts = bridge == null ? null : GameAccess.FindTower(bridge, towerId);
            if (tts?.Abilities == null) return (null, null);
            AbilityToSimulation? alty = null;
            foreach (var a in tts.Abilities.ToList())
                if (a != null && AbilityIdOf(a) == abilityId)
                {
                    alty = a;
                    break;
                }
            var created = alty?.ability?.createdBehaviors;
            if (created == null) return (null, null);
            foreach (var b in created.ToList())
            {
                if (b == null) continue;
                if (b.TryCast<TapTowerAbilityBehavior>() is { } tap)
                    return (tap.selectedTower?.Id.Id, null);
                if (b.TryCast<DoorGunner>() is { } gunner)
                    return (gunner.targetTower?.Id.Id, null);
                if (b.TryCast<Redeploy>() is { } redeploy)
                    return (redeploy.targetTower?.Id.Id, Point(redeploy.rData.vector2Value));
                if (b.TryCast<Darkshift>() is { } shift)
                    return (null, Point(shift.teleportPos));
                if (b.TryCast<PlaceProjectileAt>() is { } mine)
                    return (null, mine.hasSelectedPosition ? Point(mine.rData.vector2Value) : null);
                if (b.TryCast<Deploy>() is { } deploy)
                    return (null, Point(deploy.rData.vector2Value));
            }
            return (null, null);
        }
        catch (Exception)
        {
            return (null, null);
        }
    }

    /// <summary>Whether the Ability's own Tower now stands at <paramref name="at"/> (within a board unit).</summary>
    private static bool OwnerStandsAt(int towerId, WorldPosition at)
    {
        try
        {
            var bridge = GameAccess.Bridge;
            var tts = bridge == null ? null : GameAccess.FindTower(bridge, towerId);
            if (tts == null) return false;
            var now = GameAccess.PositionOf(tts);
            return Math.Abs(now.X - at.X) <= 1 && Math.Abs(now.Y - at.Y) <= 1;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static WorldPosition Point(Il2CppAssets.Scripts.Simulation.SMath.Vector2 v) =>
        new(GameAccess.Round2(v.x), GameAccess.Round2(v.y));
}
