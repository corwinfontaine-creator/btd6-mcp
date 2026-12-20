using System;
using System.Collections.Generic;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts.Simulation.Corvus.TowerManager;
using Il2CppAssets.Scripts.Simulation.Input;
using Il2CppAssets.Scripts.Unity.Bridge;

namespace Btd6Mcp.Game.World;

/// <summary>
/// The <c>hero</c> lens: the Hero Level, the Cash price of the next one, and the Hero Panel as a
/// generic list of controls, with ids shaped as <see cref="HeroPanelIds"/> says. All read live;
/// no hero data is hardcoded (ADR 0006). The game answers some of these reads for every Hero
/// (a Geraldo shop stock and selection-menu entries showed for Quincy in 58.2), so each source
/// is listed only for the Hero that owns it.
/// </summary>
public sealed partial class GameWorld
{
    private static IEnumerable<CapabilitySpec> HeroNeeds()
    {
        yield return Spec(ProbeRunner.Lens(Lenses.Hero),
            Need.Of<TowerToSimulation>(nameof(TowerToSimulation.hero)),
            Need.Of<HeroToSimulation>(nameof(HeroToSimulation.level)),
            Need.Of<HeroToSimulation>(nameof(HeroToSimulation.maxLevel)),
            Need.Of<HeroToSimulation>(nameof(HeroToSimulation.costToLevelUp)),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.GetCorvusSpellStatus), 2),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.GetGeraldoShopInventory), 1),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.UpdateTsmThemeInfo), 1),
            Need.Of<Il2CppAssets.Scripts.Models.Towers.TowerModel>(nameof(Il2CppAssets.Scripts.Models.Towers.TowerModel.towerSelectionMenuThemeId)),
            Need.Of<CorvusManager>(nameof(CorvusManager.LookupSpellByType), 1),
            Need.Of<GeraldoShopInventory>(nameof(GeraldoShopInventory.GetModifiedCost), 2),
            Need.Of<GeraldoShopInventory>(nameof(GeraldoShopInventory.StockItems)));
    }

    private HeroView? ReadHero(bool withPanel)
    {
        var bridge = GameAccess.Bridge;
        if (bridge == null) return null;
        var input = GameAccess.InputId(bridge);
        foreach (var tts in GameAccess.Towers(bridge))
            if (tts.owner == input && tts.hero != null)
                return HeroViewOf(tts, bridge, withPanel);
        return null;
    }

    private static HeroView HeroViewOf(TowerToSimulation tts, UnityToSimulation bridge, bool withPanel)
    {
        var hero = tts.hero;
        var level = hero.level;
        double? price = level >= hero.maxLevel ? null : Math.Round(hero.costToLevelUp);
        return new HeroView(
            Type: tts.Def.baseId,
            TowerId: tts.Id.Id,
            Level: level,
            LevelUpPrice: price,
            Panel: withPanel ? PanelOf(tts, bridge, price) : null);
    }

    private static List<HeroPanelControl> PanelOf(TowerToSimulation tts, UnityToSimulation bridge, double? levelUpPrice)
    {
        var input = GameAccess.InputId(bridge);
        var cash = bridge.GetCash(input);
        var panel = new List<HeroPanelControl>();

        // Buying the next Hero Level with Cash: the game's own PurchaseHeroLevelUp.
        if (levelUpPrice is double p)
            panel.Add(new HeroPanelControl(HeroPanelIds.LevelUp, HeroPanelKinds.Button, "Level up", p <= cash, p,
                p <= cash ? null : RejectionReasons.CannotAfford));
        else
            panel.Add(new HeroPanelControl(HeroPanelIds.LevelUp, HeroPanelKinds.Button, "Level up", false, null, RejectionReasons.TierBlocked));

        AddCorvusSpells(panel, bridge, input);
        if (tts.Def.baseId == HeroTypes.Geraldo) AddGeraldoShop(panel, bridge, input, cash, tts);
        AddSelectionMenuButtons(panel, bridge, tts);
        return panel;
    }

    private static void AddCorvusSpells(List<HeroPanelControl> panel, UnityToSimulation bridge, int input)
    {
        var sim = bridge.Simulation;
        if (sim == null || !sim.GetCorvusManagerExists(input)) return;
        var corvus = sim.GetCorvusManager(input);
        if (corvus == null) return;
        foreach (CorvusSpellType type in Enum.GetValues(typeof(CorvusSpellType)))
        {
            if (type == CorvusSpellType.None) continue;
            var spell = corvus.LookupSpellByType(type);
            if (spell == null) continue;
            var status = bridge.GetCorvusSpellStatus(type, input);
            var name = type.ToString();
            panel.Add(new HeroPanelControl(HeroPanelIds.SpellPrefix + name, HeroPanelKinds.Spell, GameAccess.Localize(name),
                status.canSpellBeCast, null, status.canSpellBeCast ? null : RejectionReasons.NotReady));
        }
    }

    private static void AddGeraldoShop(List<HeroPanelControl> panel, UnityToSimulation bridge, int input, double cash, TowerToSimulation hero)
    {
        var inventory = bridge.GetGeraldoShopInventory(input);
        if (inventory == null || inventory.StockItems == null) return;
        foreach (var item in inventory.StockItems.ToList())
        {
            if (item == null || string.IsNullOrEmpty(item.name)) continue;
            var price = (double)inventory.GetModifiedCost(item.name, true);
            string? reason = null;
            if (item.remaining <= 0) reason = RejectionReasons.NoneOwned;
            else if (price > cash) reason = RejectionReasons.CannotAfford;
            panel.Add(new HeroPanelControl(HeroPanelIds.ShopItem(item.name), HeroPanelKinds.ShopItem, GameAccess.Localize(item.name),
                reason == null, price, reason));
        }
    }

    /// <summary>
    /// Buttons the Tower's selection menu theme exposes (Rosalia modes, stance toggles and the like),
    /// from the game's own <c>UpdateTsmThemeInfo</c>. Listed only when the Hero's own model names a
    /// selection menu theme of its own (<c>towerSelectionMenuThemeId</c>): in 58.2 the game answered
    /// <c>ZephyrStance</c>, the <c>TSMThemeZephyrSense</c> toggle of the <c>ZephyrSenseToggle</c>
    /// behaviour, for Quincy, who has the default theme. Unverified: research §4 Q21.
    /// </summary>
    private static void AddSelectionMenuButtons(List<HeroPanelControl> panel, UnityToSimulation bridge, TowerToSimulation tts)
    {
        if (!HasOwnSelectionMenuTheme(tts)) return;
        Il2CppSystem.Collections.Generic.Dictionary<string, Il2CppAssets.Scripts.Models.TowerSelectionMenuTheme.TSMInfoModel>? info;
        try
        {
            info = bridge.UpdateTsmThemeInfo(tts);
        }
        catch (Exception)
        {
            return;
        }
        if (info == null) return;
        foreach (var entry in info)
        {
            if (string.IsNullOrEmpty(entry.Key)) continue;
            panel.Add(new HeroPanelControl(HeroPanelIds.UiPrefix + entry.Key, HeroPanelKinds.Mode, GameAccess.Localize(entry.Key), true));
        }
    }

    private static bool HasOwnSelectionMenuTheme(TowerToSimulation tts)
    {
        var theme = tts.Def.towerSelectionMenuThemeId;
        return !string.IsNullOrEmpty(theme) && !theme.EndsWith("Default", StringComparison.OrdinalIgnoreCase);
    }
}
