using System;
using System.Collections.Generic;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts.Models.Powers;
using Il2CppAssets.Scripts.Models.Towers;
using PowerInventory = Il2CppAssets.Scripts.Simulation.Input.PowerInventory;
using Il2CppAssets.Scripts.Unity.Bridge;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.RightMenu.Powers;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.TowerSelectionMenu;
using UnityEngine;
using UVector2 = UnityEngine.Vector2;

namespace Btd6Mcp.Game.World;

/// <summary>
/// Powers, Insta Monkeys and Geraldo shop items go through the game's own input modes, the only
/// path where the game consumes the owned item itself (ADR 0004, research §3.4):
/// <c>InputManager.PrimePower</c> / <c>PrimeInsta</c> / <c>PrimeTowerShopItem</c> with the
/// game's own button for the item, then <c>Commit</c> at a World Position, as the player's click
/// does: through <c>TryPlace</c> for Insta Monkeys, shop items and Powers placed like a Tower, and
/// through the game's own <c>CursorUp</c> for the other Powers (research 10 §2; <see cref="CommitPower"/>).
/// Nothing here grants or consumes an item directly.
///
/// <c>Prime.Item</c>: a Power id ("MonkeyBoost"); for an Insta Monkey "TowerType:t-m-b"
/// ("DartMonkey:2-0-3"); for a shop item the Geraldo item name.
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>Frames to wait for the game to enter or leave a prime mode.</summary>
    private const long PrimeFrames = PowerInputs.PrimeFrames;

    private static IEnumerable<CapabilitySpec> PrimeNeeds()
    {
        var input = new[]
        {
            Need.Of<InGame>(nameof(InGame.InputManagers)),
            Need.Of<InputManager>(nameof(InputManager.TryPlace), 0),
            Need.Of<InputManager>(nameof(InputManager.cursorPositionWorld)),
            Need.Of<InputManager>(nameof(InputManager.CancelAllPlacementActions), 0),
        };
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.Prime), PrimeKinds.Power), Concat(input,
            Need.Of<InputManager>(nameof(InputManager.PrimePower), 2),
            Need.Of<InputManager>(nameof(InputManager.inPowerMode)),
            Need.Of<PowerButton>(nameof(PowerButton.powerModel))));
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.Prime), PrimeKinds.Insta), Concat(input,
            Need.Of<InputManager>(nameof(InputManager.PrimeInsta), 2),
            Need.Of<InputManager>(nameof(InputManager.inInstaMode)),
            Need.Of<StandardInstaTowerButton>(nameof(StandardInstaTowerButton.instaTowerModel))));
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.Prime), PrimeKinds.ShopItem), Concat(input,
            Need.Of<InputManager>(nameof(InputManager.PrimeTowerShopItem), 2),
            Need.Of<InputManager>(nameof(InputManager.inGeraldoShopItemMode))));
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.Commit)), input);
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.CancelPrime)), input);

        // One capability per Power input class (PowerInputs), with what its commit needs (research 10 §2).
        var power = new[]
        {
            Need.Of<InGame>(nameof(InGame.InputManagers)),
            Need.Of<InputManager>(nameof(InputManager.PrimePower), 2),
            Need.Of<InputManager>(nameof(InputManager.inPowerMode)),
            Need.Of<InputManager>(nameof(InputManager.powerModel)),
            Need.Of<InputManager>(nameof(InputManager.ExitPowerMode), 0),
            Need.Of<InputManager>(nameof(InputManager.CancelAllPlacementActions), 0),
            Need.Of<InputManager>(nameof(InputManager.inPlacementMode)),
            Need.Of<InputManager>(nameof(InputManager.cursorPositionWorld)),
            Need.Of<PowerButton>(nameof(PowerButton.powerModel)),
            Need.Of<PowerModel>(nameof(PowerModel.tower)),
            Need.Of<Il2CppAssets.Scripts.Simulation.Simulation>(nameof(Il2CppAssets.Scripts.Simulation.Simulation.GetPowerInventory), 1),
            Need.Of<PowerInventory>(nameof(PowerInventory.GetPowerInventoryCount), 1),
            Need.Of<PowerInventory>(nameof(PowerInventory.GetPowerInventoryRemaining), 1),
        };
        var click = Concat(power,
            Need.Of<InputManager>(nameof(InputManager.CursorUp), 0),
            Need.Of<InputManager>(nameof(InputManager.cursorInWorld)),
            Need.Of<InputManager>(nameof(InputManager.ignoreFirstUp)));
        var place = Concat(power,
            Need.Of<InputManager>(nameof(InputManager.entityPositionWorld)),
            Need.Of<InputManager>(nameof(InputManager.lastValidPosition)),
            Need.Of<InputManager>(nameof(InputManager.TryPlace), 0),
            Need.Of<InputManager>(nameof(InputManager.ExitPlacementMode), 0));
        yield return ProvenPower(PowerInputClasses.Instant, click);
        yield return ProvenPower(PowerInputClasses.Track, click);
        yield return ProvenPower(PowerInputClasses.Placement, place);
        yield return Spec(CapabilityNames.PrimePower(PowerInputClasses.Other), Need.Unmapped(PowerInputs.OtherUnmapped));
    }

    /// <summary>
    /// A Power input class's capability: degraded while <see cref="PowerInputs.Unproven"/> lists the
    /// class, unless <see cref="TryUnproven"/> lets the live conformance run try it.
    /// </summary>
    private static CapabilitySpec ProvenPower(string inputClass, Need[] needs)
    {
        var name = PowerInputs.CapabilityOf(inputClass);
        return !TryUnproven && PowerInputs.Unproven.TryGetValue(inputClass, out var why)
            ? Spec(name, Concat(needs, Need.Unmapped(why)))
            : Spec(name, needs);
    }

    private static Need[] Concat(Need[] a, params Need[] b)
    {
        var all = new Need[a.Length + b.Length];
        a.CopyTo(all, 0);
        b.CopyTo(all, a.Length);
        return all;
    }

    /// <summary>
    /// What is primed now, to know how to count its consumption on Commit. For a primed Ability
    /// (<see cref="AbilityPrime"/>), Item is the Ability id, TowerId the Tower that owns it, and
    /// Gesture how its input class commits (<see cref="AbilityGestures"/>).
    /// </summary>
    private sealed record PrimeInfo(string Kind, string Item)
    {
        public int? TowerId { get; init; }
        public string? Gesture { get; init; }
        /// <summary>For a primed Ability: the game's input class of its targeting mode.</summary>
        public string? InputClass { get; init; }
    }

    private PrimeInfo? _primed;

    private static InputManager RequireInput() => CurrentInput() ?? throw new NotInMatch();

    /// <summary>The local player's InputManager, looked up again now (never kept across frames).</summary>
    private static InputManager? CurrentInput()
    {
        var inGame = InGame.instance;
        if (inGame == null) return null;
        foreach (var im in inGame.InputManagers.ToList())
            if (im != null) return im;
        return null;
    }

    private static bool InAnyPrimeNow()
    {
        var im = CurrentInput();
        return im != null && InAnyPrime(im);
    }

    private static bool InAnyPrime(InputManager im) =>
        im.inPowerMode || im.inInstaMode || im.inGeraldoShopItemMode || im.inCustomMode;

    /// <summary>
    /// A targeting mode the mod did not open (nothing is primed here): the game opened it itself,
    /// as <c>AmbushTech.PerformCustomUIAction</c> does through <c>PrimeCustomAbilityInput</c> after an
    /// untargeted press. No Plan owns it, so none would cancel it; it is closed the way
    /// <see cref="CancelPrime"/> closes one, so it cannot block every later prime.
    /// </summary>
    private void CloseForeignCustomMode(InputManager im)
    {
        if (_primed == null && im.inCustomMode) im.ExitCustomMode();
    }

    private Receipt Prime(Primitive.Prime p)
    {
        GameAccess.RequireBridge();
        var im = RequireInput();
        CloseForeignCustomMode(im);
        if (InAnyPrime(im)) return _receipts.Rejected(Frame, RejectionReasons.Other, "something is already primed; CancelPrime first");
        return p.Kind switch
        {
            PrimeKinds.Power => PrimePower(im, p.Item),
            PrimeKinds.Insta => PrimeInsta(im, p.Item),
            PrimeKinds.ShopItem => PrimeShopItem(im, p.Item),
            _ => _receipts.Rejected(Frame, RejectionReasons.Other, "unknown prime kind " + p.Kind),
        };
    }

    private Receipt PrimePower(InputManager im, string powerId)
    {
        if (OwnedPowerCount(powerId) <= 0) return _receipts.Rejected(Frame, RejectionReasons.NoneOwned);
        var inputClass = PowerInputs.ClassOf(powerId);
        var capability = PowerInputs.CapabilityOf(inputClass);
        if (!_capabilities.IsOk(capability))
        {
            _capabilities.Entries.TryGetValue(capability, out var status);
            return _receipts.Rejected(Frame, RejectionReasons.Other, "unsupported: " + (status?.DegradedReason ?? capability));
        }
        PowerButton? button = null;
        foreach (var b in Resources.FindObjectsOfTypeAll<PowerButton>())
            if (b != null && !b.isInsta && b.powerModel != null && b.powerModel.name == powerId)
            {
                button = b;
                if (b.gameObject.activeInHierarchy) break;
            }
        if (button == null)
            return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "no Power button for " + powerId + " (open the Powers menu first)");

        // The class the mod mapped must be the one the game's own model has: a Power with a
        // TowerModel opens placement mode, any other the power mode alone (research 10 §2.1).
        if ((button.powerModel.tower != null) != (inputClass == PowerInputClasses.Placement))
            return _receipts.Rejected(Frame, RejectionReasons.UiChanged,
                $"the game's {powerId} " + (button.powerModel.tower != null ? "places a Tower" : "places no Tower") + $", not what the mod maps ({inputClass})");

        im.PrimePower(button, button.powerModel);
        var mine = new PrimeInfo(PrimeKinds.Power, powerId) { Gesture = inputClass };
        _primed = mine;
        return _receipts.Open(Frame, UntilPowerPrimed(mine, inputClass == PowerInputClasses.Placement));
    }

    /// <summary>
    /// <c>PrimePower</c> only stores the button and the model; the game's <c>CheckPrimes</c> enters
    /// power mode (and for a placed Power its placement mode) on a later frame, and only while the
    /// real pointer is over the map and outside the Powers menu (research 10 §2.1). When it does not
    /// within <see cref="PrimeFrames"/>, the stored Power is cleared with the game's own
    /// <c>ExitPowerMode</c> (which clears <c>powerButton</c> and <c>powerModel</c>), so a later move of
    /// the pointer onto the map cannot open the mode with no Plan to close it.
    /// </summary>
    private ReceiptBook.Settle UntilPowerPrimed(PrimeInfo mine, bool placement) => UntilPrimed(
        m => m.inPowerMode && (!placement || m.inPlacementMode),
        mine,
        im =>
        {
            if (im != null && (im.inPowerMode || im.powerModel != null)) im.CancelAllPlacementActions();
            if (im != null && im.powerModel != null) im.ExitPowerMode();
            return "the game did not enter its power mode: it does so only while the pointer is over the map, outside the Powers menu";
        });

    private Receipt PrimeInsta(InputManager im, string item)
    {
        var (type, tiers) = SplitInsta(item);
        if (type == null) return _receipts.Rejected(Frame, RejectionReasons.Other, "an Insta Monkey item is \"TowerType:t-m-b\"");
        if (OwnedInstaCount(type, tiers) <= 0) return _receipts.Rejected(Frame, RejectionReasons.NoneOwned);

        StandardInstaTowerButton? button = null;
        foreach (var b in Resources.FindObjectsOfTypeAll<StandardInstaTowerButton>())
        {
            var m = b == null ? null : b.instaTowerModel;
            if (m == null || m.baseId != type || TiersText(m.tiers) != tiers) continue;
            button = b;
            if (b!.gameObject.activeInHierarchy) break;
        }
        if (button == null)
            return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "no Insta Monkey button for " + item + " (open the Insta Monkeys menu first)");

        im.PrimeInsta(button, button.instaTowerModel);
        _primed = new PrimeInfo(PrimeKinds.Insta, item);
        return _receipts.Open(Frame, UntilPrimed(m => m.inInstaMode));
    }

    private Receipt PrimeShopItem(InputManager im, string itemName)
    {
        var bridge = GameAccess.RequireBridge();
        var model = bridge.Model.GetGeraldoItemWithName(itemName);
        if (model == null) return _receipts.Rejected(Frame, RejectionReasons.Other, "unknown shop item " + itemName);
        TowerBasedShopMenuItemUi? itemUi = null;
        var want = GameAccess.Fold(itemName);
        foreach (var ui in Resources.FindObjectsOfTypeAll<TowerBasedShopMenuItemUi>())
            if (ui != null && ui.gameObject.activeInHierarchy && GameAccess.Fold(ui.gameObject.name).Contains(want))
            {
                itemUi = ui;
                break;
            }
        if (itemUi == null)
            return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "no shop button for " + itemName + " (select the Hero first)");

        im.PrimeTowerShopItem(itemUi, model);
        _primed = new PrimeInfo(PrimeKinds.ShopItem, itemName);
        return _receipts.Open(Frame, UntilPrimed(m => m.inGeraldoShopItemMode));
    }

    /// <summary>
    /// Accepted once the game entered the input mode <paramref name="primed"/> reads; refused
    /// <c>ui_changed</c> after <see cref="PrimeFrames"/>, once <paramref name="onTimeout"/> (when given)
    /// cleared what the game stored and said why.
    /// <para>
    /// The check runs on every Observe while its receipt is pending. Given <paramref name="mine"/>,
    /// it acts only on that prime: once it was cancelled or replaced, it closes its receipt and
    /// touches neither <c>_primed</c> nor the game's mode, which belong to a later prime.
    /// </para>
    /// </summary>
    private ReceiptBook.Settle UntilPrimed(Func<InputManager, bool> primed, PrimeInfo? mine = null, Func<InputManager?, string>? onTimeout = null) => (pending, frames) =>
    {
        if (mine != null && !ReferenceEquals(_primed, mine))
            return pending with { Status = ReceiptStatus.Rejected, Reason = RejectionReasons.Other, Raw = "the prime was cancelled or replaced" };
        var im = CurrentInput();
        if (im != null && primed(im)) return pending with { Status = ReceiptStatus.Accepted };
        if (frames <= PrimeFrames) return null;
        if (onTimeout == null)
            return pending with { Status = ReceiptStatus.Rejected, Reason = RejectionReasons.UiChanged, Raw = "the game did not enter its input mode" };
        _primed = null;
        return pending with { Status = ReceiptStatus.Rejected, Reason = RejectionReasons.UiChanged, Raw = onTimeout(im) };
    };

    /// <summary>
    /// Commit the open prime where the player would click: the cursor's world position is set to
    /// the target and the game's own <c>TryPlace</c> runs, so the game does its own location check
    /// and consumes the item itself. Accepted once the prime mode closed with one item fewer.
    /// </summary>
    private Receipt Commit(Primitive.Commit p)
    {
        var bridge = GameAccess.RequireBridge();
        var im = RequireInput();
        if (!InAnyPrime(im) || _primed == null)
            return _receipts.Rejected(Frame, RejectionReasons.Other, "nothing is primed");
        if (_primed.Kind == AbilityPrime) return CommitAbility(bridge, im, p, _primed);
        if (_primed.Kind == PrimeKinds.Power) return CommitPower(bridge, im, p, _primed);

        var at = p.At;
        if (p.OnTower is int towerId)
        {
            var tts = GameAccess.FindTower(bridge, towerId);
            if (tts == null) return NoTower(towerId);
            at = GameAccess.PositionOf(tts);
        }

        var primed = _primed;
        var before = OwnedCount(primed);
        var pos = GameAccess.ToVector(at);
        // The Insta Monkey or shop item's Placement Ghost, put at the target: TryPlace places at the
        // ghost, not the cursor (research 10 §2.3).
        im.cursorPositionWorld = pos;
        PlaceGhostAt(im, pos);

        return _receipts.Open(Frame, (pending, frames) =>
        {
            if (InAnyPrimeNow())
                return frames > PrimeFrames
                    ? pending with { Status = ReceiptStatus.Rejected, Reason = RejectionReasons.InvalidPlacement, Raw = "still primed; the game refused this position" }
                    : null;
            _primed = null;
            var after = OwnedCount(primed);
            return after < before
                ? pending with { Status = ReceiptStatus.Accepted }
                : frames > PrimeFrames
                    ? pending with { Status = ReceiptStatus.Rejected, Reason = RejectionReasons.Other, Raw = $"prime closed but nothing was consumed ({before} before, {after} after)" }
                    : null;
        });
    }

    /// <summary>
    /// The player's click with a Power primed, the way the game's own UI commits its class
    /// (research 10 §2.2-2.3), with the cursor at the target (the real pointer is never read):
    /// <list type="bullet">
    /// <item>instant and track: the game's own click handler, <c>InputManager.CursorUp</c>, whose power
    /// branch runs <c>CheckPowerLocation</c> at the cursor, consumes and activates the Power, tells the
    /// Powers menu, and leaves power mode. Its first call after a prime is the release of the button
    /// press, which the game swallows (<c>ignoreFirstUp</c>, set by <c>PrimePower</c>); the click
    /// follows it;</item>
    /// <item>placement: the Placement Ghost put at the target, then <c>TryPlace</c>
    /// (<see cref="PlaceGhostAt"/>), whose callback places the Power's Tower.</item>
    /// </list>
    /// Accepted only on what the game itself records: for a placed Power the new Tower, read back
    /// with its position; otherwise the Match's own count of that Power
    /// (<c>PowerInventory.GetPowerInventoryCount</c>/<c>Remaining</c>) or the Profile's. Refused at once
    /// when the game kept its mode open. Nothing here consumes, activates or places anything itself.
    /// </summary>
    private Receipt CommitPower(UnityToSimulation bridge, InputManager im, Primitive.Commit p, PrimeInfo primed)
    {
        if (!im.inPowerMode) return _receipts.Rejected(Frame, RejectionReasons.Other, "the game's power mode is not open");
        var model = im.powerModel;
        var pos = GameAccess.ToVector(p.At);
        if (primed.Gesture == PowerInputClasses.Placement)
        {
            if (!im.inPlacementMode)
                return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "the game did not open its Placement Ghost for this Power");
            var want = model?.tower;
            var before = new HashSet<int>();
            foreach (var t in GameAccess.Towers(bridge)) before.Add(t.Id.Id);
            im.cursorPositionWorld = pos;
            PlaceGhostAt(im, pos);
            // TryPlace leaves power mode among its exits once it placed (research 10 §2.3); a refused
            // point returns with the mode open, as PlaceGhost reads an Ability's custom mode (Medium,
            // not yet run live).
            if (im.inPowerMode)
                return _receipts.Rejected(Frame, RejectionReasons.InvalidPlacement,
                    "it cannot stand there (the game's placement rules refused the point and kept its power mode open)");
            return _receipts.Open(Frame, (pending, frames) =>
            {
                var b = GameAccess.Bridge;
                if (b != null)
                    foreach (var t in GameAccess.Towers(b))
                        // Only the Power's own Tower: GetAllTowers also lists sub-towers (sentries)
                        // that other Towers make meanwhile.
                        if (!before.Contains(t.Id.Id) && IsPowerTower(t.Def, want))
                        {
                            _primed = null;
                            // TryPlace keeps placement mode open after a success in drop-and-lock or
                            // nudge mode (research 09 §2): closed here, as the game closes it otherwise.
                            if (CurrentInput() is { } m && (m.inPlacementMode || m.inPowerMode)) m.CancelAllPlacementActions();
                            return pending with { Status = ReceiptStatus.Accepted, TowerId = t.Id.Id, At = GameAccess.PositionOf(t) };
                        }
                return frames > PrimeFrames
                    ? pending with
                    {
                        Status = ReceiptStatus.Rejected, Reason = RejectionReasons.InvalidPlacement,
                        Raw = "it cannot stand there (the game's placement rules refused the point), so no Tower appeared",
                    }
                    : null;
            });
        }

        var usedBefore = MatchCount(bridge, model);
        var ownedBefore = OwnedPowerCount(primed.Item);
        var swallowed = im.ignoreFirstUp;
        Release(im, pos);
        if (swallowed && im.inPowerMode && !im.inPlacementMode) Release(im, pos);
        if (im.inPowerMode)
        {
            // CheckAndConsumePower (the Match's own HasInventory) also ends the click with the mode
            // open (research 10 §2.2 step 3): a Match with none left is not blamed on the point.
            if (MatchCount(bridge, model) is { Left: <= 0 })
                return _receipts.Rejected(Frame, RejectionReasons.Other,
                    "the Match's own count of this Power has none left, so the game kept its power mode open and nothing was used");
            return primed.Gesture == PowerInputClasses.Track
                ? _receipts.Rejected(Frame, RejectionReasons.InvalidPlacement,
                    "the game kept its power mode open, so nothing was used: not a point on the Track, or the Match's own Power count said no")
                : _receipts.Rejected(Frame, RejectionReasons.Other,
                    "the game kept its power mode open, so nothing was used (its location check or the Match's own Power count said no; some Powers cannot be used between Rounds)");
        }
        _primed = null;
        return _receipts.Open(Frame, (pending, frames) =>
        {
            var b = GameAccess.Bridge;
            if (b != null && (MatchCount(b, model) != usedBefore || OwnedPowerCount(primed.Item) < ownedBefore))
                return pending with { Status = ReceiptStatus.Accepted };
            return frames > PrimeFrames
                ? pending with
                {
                    Status = ReceiptStatus.Rejected, Reason = RejectionReasons.Other,
                    Raw = usedBefore is null
                        ? "the game left its power mode, but the Match's own count of the Power could not be read and the Profile's did not change: unknown whether it was used"
                        : "the game left its power mode but its counts of the Power did not change: it may have cancelled the click (the pointer must be over the map)",
                }
                : null;
        });
    }

    /// <summary>The Tower a placed Power stands as: the Power's own <c>TowerModel</c>, by name or base id.</summary>
    private static bool IsPowerTower(TowerModel? def, TowerModel? want) =>
        def != null && want != null && (def.name == want.name || def.baseId == want.baseId);

    /// <summary>One release of the pointer at <paramref name="pos"/>: the game's own <c>CursorUp</c>, with the cursor there and in the world.</summary>
    private static void Release(InputManager im, UVector2 pos)
    {
        im.cursorPositionWorld = pos;
        im.cursorInWorld = true;
        im.CursorUp();
    }

    /// <summary>
    /// The Match's own record of this Power, read only: how many were used and how many are left
    /// (<c>Simulation.GetPowerInventory</c>), as one number that changes when either does. Null when unreadable.
    /// </summary>
    private static (int Used, int Left)? MatchCount(UnityToSimulation bridge, PowerModel? model)
    {
        try
        {
            if (model == null) return null;
            var inventory = bridge.Simulation?.GetPowerInventory(GameAccess.InputId(bridge));
            if (inventory == null) return null;
            return (inventory.GetPowerInventoryCount(model), inventory.GetPowerInventoryRemaining(model));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private Receipt CancelPrime()
    {
        if (GameAccess.Bridge == null) return _receipts.Accepted(Frame, "no Match");
        var im = RequireInput();
        _primed = null;
        // A Power the game stored but never entered power mode for (research 10 §2.1) is cleared too.
        if (im.inPowerMode || im.powerModel != null) im.ExitPowerMode();
        if (im.inInstaMode) im.ExitInstaMode();
        if (im.inGeraldoShopItemMode) im.ExitGeraldoItemMode();
        if (im.inCustomMode) im.ExitCustomMode();
        // ExitCustomMode leaves the Placement Ghost a Darkshift, Deploy or Redeploy opened, with the
        // Ability's TowerPlacementSuccess still its callback (research 09 §2): close that too.
        if (InAnyPrime(im) || im.customInput != null || im.inPlacementMode) im.CancelAllPlacementActions();
        return _receipts.Accepted(Frame);
    }

    // ---------------------------------------------------------------- owned counts (read only)

    private int OwnedCount(PrimeInfo primed) => primed.Kind switch
    {
        PrimeKinds.Power => OwnedPowerCount(primed.Item),
        PrimeKinds.Insta => SplitInsta(primed.Item) is ({ } t, var tiers) ? OwnedInstaCount(t, tiers) : 0,
        PrimeKinds.ShopItem => GeraldoRemaining(primed.Item),
        _ => 0,
    };

    private static int OwnedPowerCount(string powerId)
    {
        var profile = GameAccess.Profile;
        if (profile?.powersData == null || !profile.powersData.ContainsKey(powerId)) return 0;
        return profile.powersData[powerId]?.Quantity ?? 0;
    }

    private static int OwnedInstaCount(string type, string tiers)
    {
        var profile = GameAccess.Profile;
        if (profile?.instaTowers == null || !profile.instaTowers.ContainsKey(type)) return 0;
        var total = 0;
        foreach (var insta in profile.instaTowers[type])
            if (insta != null && TiersText(insta.tiers) == tiers) total += insta.Quantity;
        return total;
    }

    private static int GeraldoRemaining(string itemName)
    {
        var bridge = GameAccess.Bridge;
        if (bridge == null) return 0;
        var stock = bridge.GetGeraldoShopInventory(GameAccess.InputId(bridge))?.GetStockItem(itemName);
        return stock?.remaining ?? 0;
    }

    private static (string? Type, string Tiers) SplitInsta(string item)
    {
        var i = item.IndexOf(':');
        if (i <= 0 || i == item.Length - 1) return (null, "");
        return (item.Substring(0, i), item.Substring(i + 1));
    }
}
