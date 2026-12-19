using System;
using System.Collections.Generic;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts.Models.GeraldoItems;
using Il2CppAssets.Scripts.Simulation.Corvus.TowerManager;
using Il2CppAssets.Scripts.Unity.Bridge;

namespace Btd6Mcp.Game.World;

/// <summary>
/// <c>PanelControl(tower, control, pos?)</c>: one Hero Panel control the <c>hero</c> lens listed.
/// <list type="bullet">
/// <item><c>level_up</c>: buy the next Hero Level with Cash, <c>PurchaseHeroLevelUp</c> (the
/// cash-charging Player Path; <c>UpgradeHeroToLevel</c> is not used, research 07).</item>
/// <item><c>spell:X</c>: cast a Corvus spell, <c>ActivateCorvusSpell</c>.</item>
/// <item><c>shop:X</c>: buy a Geraldo item at a World Position, <c>CheckGeraldoPurchaseLocation</c>
/// then <c>PurchaseGeraldoItem</c>; the game charges its own price.</item>
/// <item><c>ui:X</c>: a selection-menu theme button, <c>PerformTsmThemeAction</c>.</item>
/// </list>
/// </summary>
public sealed partial class GameWorld
{
    private static IEnumerable<CapabilitySpec> HeroPanelNeeds()
    {
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.PanelControl)),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.PurchaseHeroLevelUp), 3),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.ActivateCorvusSpell), 2),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.CheckGeraldoPurchaseLocation), 3),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.PurchaseGeraldoItem), 3),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.PerformTsmThemeAction), 4),
            Need.Of<CorvusManager>(nameof(CorvusManager.LookupSpellByType), 1));
    }

    private Receipt PanelControl(Primitive.PanelControl p)
    {
        var bridge = GameAccess.RequireBridge();
        var tts = TowerOrNull(bridge, p.TowerId);
        if (tts == null) return NoTower(p.TowerId);
        var input = GameAccess.InputId(bridge);
        var control = p.Control ?? "";

        if (control == LevelUpControl) return HeroLevelUp(bridge, tts, input);
        if (control.StartsWith(SpellPrefix, StringComparison.Ordinal))
            return CorvusSpell(bridge, input, control.Substring(SpellPrefix.Length));
        if (control.StartsWith(ShopPrefix, StringComparison.Ordinal))
            return GeraldoItem(bridge, input, control.Substring(ShopPrefix.Length), p.At);
        if (control.StartsWith(UiPrefix, StringComparison.Ordinal))
            return ThemeButton(bridge, tts, input, control.Substring(UiPrefix.Length));
        return _receipts.Rejected(Frame, RejectionReasons.Other, "unknown Hero Panel control " + control);
    }

    private Receipt HeroLevelUp(UnityToSimulation bridge, TowerToSimulation tts, int input)
    {
        if (tts.hero == null) return _receipts.Rejected(Frame, RejectionReasons.Other, "this Tower is not a Hero");
        var hero = tts.hero;
        if (hero.level >= hero.maxLevel) return _receipts.Rejected(Frame, RejectionReasons.TierBlocked);
        var price = hero.costToLevelUp;
        var cash = bridge.GetCash(input);
        if (price > cash)
            return _receipts.Rejected(Frame, RejectionReasons.CannotAfford, $"price {Math.Round(price)}, have {Math.Floor(cash)}");

        var state = new CallbackState { Reason = RejectionReasons.CannotAfford };
        var receipt = _receipts.Open(Frame, FromCallback(state, "PurchaseHeroLevelUp"));
        bridge.PurchaseHeroLevelUp(input, tts.Id, Record(state));
        return receipt;
    }

    private Receipt CorvusSpell(UnityToSimulation bridge, int input, string spellName)
    {
        if (!Enum.TryParse<CorvusSpellType>(spellName, ignoreCase: true, out var type) || type == CorvusSpellType.None)
            return _receipts.Rejected(Frame, RejectionReasons.Other, "unknown spell " + spellName);
        var sim = bridge.Simulation;
        if (sim == null || !sim.GetCorvusManagerExists(input))
            return _receipts.Rejected(Frame, RejectionReasons.Other, "no Corvus in this Match");
        var spell = sim.GetCorvusManager(input)?.LookupSpellByType(type);
        if (spell == null) return _receipts.Rejected(Frame, RejectionReasons.Locked);
        if (!bridge.GetCorvusSpellStatus(type, input).canSpellBeCast) return _receipts.Rejected(Frame, RejectionReasons.NotReady);

        var receipt = _receipts.Open(Frame, AfterDrain());
        bridge.ActivateCorvusSpell(input, spell.corvusSpellModel);
        return receipt;
    }

    private Receipt GeraldoItem(UnityToSimulation bridge, int input, string itemName, WorldPosition? at)
    {
        if (at == null) return _receipts.Rejected(Frame, RejectionReasons.Other, "a Geraldo item needs a World Position");
        var inventory = bridge.GetGeraldoShopInventory(input);
        if (inventory == null) return _receipts.Rejected(Frame, RejectionReasons.Other, "no Geraldo in this Match");
        GeraldoItemModel? model = null;
        if (inventory.geraldoItemModelsByName != null && inventory.geraldoItemModelsByName.ContainsKey(itemName))
            model = inventory.geraldoItemModelsByName[itemName];
        model ??= bridge.Model.GetGeraldoItemWithName(itemName);
        if (model == null) return _receipts.Rejected(Frame, RejectionReasons.Other, "unknown Geraldo item " + itemName);

        var stock = inventory.GetStockItem(itemName);
        var remainingBefore = stock?.remaining ?? 0;
        if (stock != null && remainingBefore <= 0) return _receipts.Rejected(Frame, RejectionReasons.NoneOwned);
        var price = inventory.GetModifiedCost(itemName, true);
        if (price > bridge.GetCash(input)) return _receipts.Rejected(Frame, RejectionReasons.CannotAfford);

        var pos = GameAccess.ToVector(at);
        if (!bridge.CheckGeraldoPurchaseLocation(pos, input, model))
            return _receipts.Rejected(Frame, RejectionReasons.InvalidPlacement);

        var receipt = _receipts.Open(Frame, AfterDrain(() =>
        {
            var b = GameAccess.Bridge;
            var s = b?.GetGeraldoShopInventory(input)?.GetStockItem(itemName);
            return s == null || s.remaining < remainingBefore;
        }));
        bridge.PurchaseGeraldoItem(input, pos, model);
        return receipt;
    }

    private Receipt ThemeButton(UnityToSimulation bridge, TowerToSimulation tts, int input, string buttonId)
    {
        var info = bridge.UpdateTsmThemeInfo(tts);
        if (info == null || !info.ContainsKey(buttonId))
            return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "no selection-menu button " + buttonId);
        var receipt = _receipts.Open(Frame, AfterDrain());
        bridge.PerformTsmThemeAction(input, tts.Id, buttonId, info[buttonId]);
        return receipt;
    }
}
