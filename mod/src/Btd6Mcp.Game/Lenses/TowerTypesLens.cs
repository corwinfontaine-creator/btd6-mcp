using System;
using System.Collections.Generic;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts.Models;
using Il2CppAssets.Scripts.Models.TowerSets;
using Il2CppAssets.Scripts.Unity.Bridge;

namespace Btd6Mcp.Game.World;

/// <summary>
/// The <c>tower_types</c> and <c>names(kind)</c> lenses. Every id and name is read live from the
/// game's models (ADR 0006); nothing is hardcoded. Costs come from the Match's own
/// <c>GetTowerCost</c>, so they are at the current Difficulty with discounts applied.
/// </summary>
public sealed partial class GameWorld
{
    private static IEnumerable<CapabilitySpec> TowerTypesNeeds()
    {
        yield return Spec(ProbeRunner.Lens(Lenses.TowerTypes),
            Need.Of<GameModel>(nameof(GameModel.towerSet)),
            Need.Of<GameModel>(nameof(GameModel.heroSet)),
            Need.Of<GameModel>(nameof(GameModel.GetTowerFromId), 1),
            Need.Of<TowerDetailsModel>(nameof(TowerDetailsModel.towerId)),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.GetTowerCost), 2),
            Need.Of<Il2CppAssets.Scripts.Unity.Player.Btd6Player>(nameof(Il2CppAssets.Scripts.Unity.Player.Btd6Player.HasUnlockedTower), 2),
            Need.Of<Il2CppAssets.Scripts.Unity.Player.Btd6Player>(nameof(Il2CppAssets.Scripts.Unity.Player.Btd6Player.HasUnlockedHero), 2));
        yield return Spec(ProbeRunner.Lens(Lenses.Names),
            Need.Of<GameModel>(nameof(GameModel.towerSet)),
            Need.Of<GameModel>(nameof(GameModel.powers)),
            Need.Of<GameModel>(nameof(GameModel.allKnowledge)),
            Need.Of<GameModel>(nameof(GameModel.upgrades)),
            Need.Of<Il2CppAssets.Scripts.Models.Profile.ProfileModel>(nameof(Il2CppAssets.Scripts.Models.Profile.ProfileModel.savedMaps)),
            Need.Of<Il2CppAssets.Scripts.Data.MapSets.MapSet>(nameof(Il2CppAssets.Scripts.Data.MapSets.MapSet.StandardMaps)),
            Need.OfStatic(typeof(Il2CppAssets.Scripts.Models.Difficulty.ModeType), nameof(Il2CppAssets.Scripts.Models.Difficulty.ModeType.allModes)));
    }

    private IReadOnlyList<TowerTypeView>? ReadTowerTypes()
    {
        var bridge = GameAccess.Bridge;
        var model = bridge?.Model ?? GameAccess.MenuModel;
        if (model == null) return null;
        var player = Player();
        var result = new List<TowerTypeView>();

        void Add(TowerDetailsModel? d, string kind)
        {
            if (d == null || string.IsNullOrEmpty(d.towerId)) return;
            var tm = model.GetTowerFromId(d.towerId);
            double? cost = null;
            if (bridge != null && tm != null)
                cost = Math.Round(bridge.GetTowerCost(tm, GameAccess.InputId(bridge)));
            var locked = false;
            if (player != null)
                locked = kind == TowerTypeKinds.Hero
                    ? !player.HasUnlockedHero(d.towerId, false)
                    : !player.HasUnlockedTower(d.towerId, false);
            result.Add(new TowerTypeView(d.towerId, GameAccess.Localize(d.towerId), kind, cost, locked));
        }

        if (model.towerSet != null)
            foreach (var d in model.towerSet) Add(d, TowerTypeKinds.Tower);
        if (model.heroSet != null)
            foreach (var d in model.heroSet) Add(d, TowerTypeKinds.Hero);
        return result;
    }

    private NamesView? ReadNames(string kind)
    {
        var model = GameAccess.MatchModel ?? GameAccess.MenuModel;
        if (model == null) return null;
        var entries = new List<NameEntry>();
        void Add(string? id)
        {
            if (!string.IsNullOrEmpty(id)) entries.Add(new NameEntry(id, GameAccess.Localize(id)));
        }

        switch (kind)
        {
            case NameKinds.TowerType:
                // Heroes are Tower Types too (place_tower places the selected Hero, design §3.2), as
                // FakeWorld already assumed; live, 58.2, place_tower "Quincy" answered unknown_name without them.
                if (model.towerSet != null) foreach (var d in model.towerSet) Add(d?.towerId);
                if (model.heroSet != null) foreach (var d in model.heroSet) Add(d?.towerId);
                break;
            case NameKinds.Hero:
                if (model.heroSet != null) foreach (var d in model.heroSet) Add(d?.towerId);
                break;
            case NameKinds.Power:
                if (model.powers != null)
                    foreach (var p in model.powers)
                        if (p != null && !p.isHidden)
                            Add(p.name);
                break;
            case NameKinds.MonkeyKnowledge:
                if (model.allKnowledge != null) foreach (var k in model.allKnowledge) Add(k?.name);
                break;
            case NameKinds.Upgrade:
                if (model.upgrades != null) foreach (var u in model.upgrades) Add(u?.name);
                break;
            case NameKinds.Save:
                // id = Map id, display = "round N" (N as the player sees it), as Core's start_match
                // and continue_save read it.
                var saved = GameAccess.Profile?.savedMaps;
                if (saved != null)
                    foreach (var entry in saved)
                        if (!string.IsNullOrEmpty(entry.Key) && entry.Value != null)
                            entries.Add(new NameEntry(entry.Key, "round " + (entry.Value.round + 1)));
                break;
            case NameKinds.InstaPack:
                // The Store's Insta Monkey packs have no stable model list the mod can read without
                // opening the Store; the shop's own buttons are read through the ui lens instead.
                // Live conformance must confirm this (Purchases of insta packs answer unknown_name).
                break;
            case NameKinds.Map:
                foreach (var m in MapIds()) Add(m);
                break;
            case NameKinds.Difficulty:
                foreach (var d in Il2CppAssets.Scripts.Models.Difficulty.DifficultyType.allDifficulties) Add(d);
                break;
            case NameKinds.Mode:
                foreach (var m in Il2CppAssets.Scripts.Models.Difficulty.ModeType.allModes) Add(m);
                // The game's id for CHIMPS is "Clicks"; players say CHIMPS (live, 58.2).
                if (entries.Exists(e => e.Id == "Clicks")) entries.Add(new NameEntry("Clicks", "CHIMPS"));
                break;
            default:
                return new NamesView(kind, entries);
        }
        return new NamesView(kind, entries);
    }

    private static Il2CppAssets.Scripts.Unity.Player.Btd6Player? Player()
    {
        if (GameAccess.Profile == null) return null;
        try
        {
            return BTD_Mod_Helper.Extensions.GameExt.GetBtd6Player(Il2CppAssets.Scripts.Unity.Game.instance);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Map ids from the game's own map list.</summary>
    private static IEnumerable<string> MapIds()
    {
        var maps = Il2CppAssets.Scripts.Data.GameData.Instance?.mapSet?.StandardMaps;
        if (maps == null) yield break;
        foreach (var m in maps.ToList())
            if (m != null && !string.IsNullOrEmpty(m.id))
                yield return m.id;
    }
}
