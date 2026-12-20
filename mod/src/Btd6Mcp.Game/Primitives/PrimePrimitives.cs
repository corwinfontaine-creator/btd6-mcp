using System;
using System.Collections.Generic;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts.Models.Powers;
using Il2CppAssets.Scripts.Models.Towers;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.RightMenu.Powers;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.TowerSelectionMenu;
using UnityEngine;

namespace Btd6Mcp.Game.World;

/// <summary>
/// Powers, Insta Monkeys and Geraldo shop items go through the game's own input modes, the only
/// path where the game consumes the owned item itself (ADR 0004, research §3.4):
/// <c>InputManager.PrimePower</c> / <c>PrimeInsta</c> / <c>PrimeTowerShopItem</c> with the
/// game's own button for the item, then <c>Commit</c> at a World Position through
/// <c>TryPlace</c>, as the player's click does. Nothing here grants or consumes an item directly.
///
/// <c>Prime.Item</c>: a Power id ("MonkeyBoost"); for an Insta Monkey "TowerType:t-m-b"
/// ("DartMonkey:2-0-3"); for a shop item the Geraldo item name.
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>Frames to wait for the game to enter or leave a prime mode.</summary>
    private const long PrimeFrames = 60;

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
        PowerButton? button = null;
        foreach (var b in Resources.FindObjectsOfTypeAll<PowerButton>())
            if (b != null && !b.isInsta && b.powerModel != null && b.powerModel.name == powerId)
            {
                button = b;
                if (b.gameObject.activeInHierarchy) break;
            }
        if (button == null)
            return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "no Power button for " + powerId + " (open the Powers menu first)");

        im.PrimePower(button, button.powerModel);
        _primed = new PrimeInfo(PrimeKinds.Power, powerId);
        return _receipts.Open(Frame, UntilPrimed(m => m.inPowerMode));
    }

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

    private static ReceiptBook.Settle UntilPrimed(Func<InputManager, bool> primed) => (pending, frames) =>
        CurrentInput() is { } im && primed(im)
            ? pending with { Status = ReceiptStatus.Accepted }
            : frames > PrimeFrames
                ? pending with { Status = ReceiptStatus.Rejected, Reason = RejectionReasons.UiChanged, Raw = "the game did not enter its input mode" }
                : null;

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
        im.cursorPositionWorld = pos;
        im.TryPlace();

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

    private Receipt CancelPrime()
    {
        if (GameAccess.Bridge == null) return _receipts.Accepted(Frame, "no Match");
        var im = RequireInput();
        _primed = null;
        if (im.inPowerMode) im.ExitPowerMode();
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
