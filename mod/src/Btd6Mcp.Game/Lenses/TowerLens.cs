using System;
using System.Collections.Generic;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts.Models.Towers;
using Il2CppAssets.Scripts.Unity.Bridge;

namespace Btd6Mcp.Game.World;

/// <summary>
/// The <c>tower(id)</c> lens: next price and allowed-or-why per Upgrade Path, Targeting options,
/// Abilities with cooldowns, sell value and Paragon facts. Every answer comes from the game's own
/// checks (no crosspath or price rules here, ADR 0006).
/// </summary>
public sealed partial class GameWorld
{
    private static IEnumerable<CapabilitySpec> TowerLensNeeds()
    {
        yield return Spec(ProbeRunner.Lens(Lenses.Tower),
            Need.Of<TowerToSimulation>(nameof(TowerToSimulation.IsUpgradeBlocked), 3),
            Need.Of<TowerToSimulation>(nameof(TowerToSimulation.GetMaxTierForPath), 1),
            Need.Of<TowerToSimulation>(nameof(TowerToSimulation.CanUpgradeToParagon), 0),
            Need.Of<TowerToSimulation>(nameof(TowerToSimulation.GetTargetTypeCustomInputClass), 0),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.IsUpgradeLocked), 3),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.GetUpgradeCost), 5),
            Need.Of<TowerModel>(nameof(TowerModel.targetTypes)),
            Need.Of<TowerModel>(nameof(TowerModel.paragonUpgrade)),
            Need.Of<AbilityToSimulation>(nameof(AbilityToSimulation.CooldownRemaining)),
            Need.Of<AbilityToSimulation>(nameof(AbilityToSimulation.IsActive)),
            Need.Of<AbilityToSimulation>(nameof(AbilityToSimulation.GetCustomInputClass), 1));
    }

    private TowerDetailView? ReadTower(int towerId)
    {
        var bridge = GameAccess.Bridge;
        if (bridge == null) return null;
        var tts = GameAccess.FindTower(bridge, towerId);
        if (tts == null) return null;
        var cash = bridge.GetCash(GameAccess.InputId(bridge));

        // A Hero has a Hero Level, not Tiers: the game keeps it in the model's top Tier (live, 58.2).
        var hero = tts.hero;
        var paths = new List<UpgradePathView>();
        if (hero == null)
            for (var path = 0; path < 3; path++)
                paths.Add(UpgradePathOf(bridge, tts, path, cash));

        var options = new List<string>();
        var types = tts.Def.targetTypes;
        if (types != null && !tts.IsTargetTypeSwitchingLocked)
            foreach (var t in types)
                if (t != null && !string.IsNullOrEmpty(t.id))
                    options.Add(t.id);

        var abilities = new List<AbilityView>();
        var list = tts.Abilities;
        if (list != null)
            foreach (var a in list.ToList())
            {
                if (a == null || a.IsPassive) continue;
                var inputMode = AbilityInputClass(a);
                var target = AbilityTargetOf(inputMode);
                abilities.Add(new AbilityView(
                    Id: AbilityIdOf(a),
                    Name: GameAccess.Localize(a.model?.displayName),
                    // As the Ability's button checks it: ready, not still active, and usable now.
                    Ready: a.IsReady && !a.IsActive && a.CanUseAbility(),
                    CooldownRemainingSec: Math.Max(0, Math.Round(a.CooldownRemaining, 1)),
                    Target: target,
                    ValidTargets: target == AbilityTargets.Tower ? ValidTargetsOf(bridge, a) : null,
                    InputMode: string.IsNullOrEmpty(inputMode) || inputMode == UnreadableInputClass ? null : inputMode));
            }

        return new TowerDetailView(
            Id: tts.Id.Id,
            Type: tts.Def.baseId,
            Tiers: hero == null ? GameAccess.TiersOf(tts) : HeroTiers,
            At: GameAccess.PositionOf(tts),
            Targeting: TargetingOf(tts),
            TargetingOptions: options,
            Paths: paths,
            Abilities: abilities,
            Sell: Math.Floor(tts.sellFor),
            CanTargetPoint: !string.IsNullOrEmpty(SafeTargetInputClass(tts)),
            Paragon: hero == null ? ParagonOf(bridge, tts, cash) : null,
            Level: hero?.level);
    }

    /// <summary>What a Hero reports as Tiers: it has none.</summary>
    internal const string HeroTiers = "0-0-0";

    private static UpgradePathView UpgradePathOf(UnityToSimulation bridge, TowerToSimulation tts, int path, double cash)
    {
        var tier = GameAccess.TierOf(tts, path);
        var nextId = NextUpgradeName(tts, path);
        if (nextId == null || tts.IsNotUpgradeable)
            return new UpgradePathView(path, tier, null, null, false, RejectionReasons.TierBlocked);

        var nextTier = tier + 1;
        var price = NextUpgradePrice(tts, path);
        var name = GameAccess.Localize(nextId);

        if (bridge.IsUpgradeLocked(tts.Id, path, nextTier))
            return new UpgradePathView(path, tier, name, price, false, RejectionReasons.Locked);
        if (tts.IsUpgradeBlocked(path, nextTier, out _))
            return new UpgradePathView(path, tier, name, price, false, RejectionReasons.TierBlocked);
        if (price is double p && p > cash)
            return new UpgradePathView(path, tier, name, price, false, RejectionReasons.CannotAfford);
        return new UpgradePathView(path, tier, name, price, true);
    }

    private static ParagonView? ParagonOf(UnityToSimulation bridge, TowerToSimulation tts, double cash)
    {
        if (tts.IsParagon) return new ParagonView(false, null, ParagonDegreeOf(tts));
        if (tts.Def.paragonUpgrade == null) return null;
        var price = Math.Round(bridge.GetUpgradeCost(tts.Id, 0, 6, -1f, true));
        if (!tts.CanUpgradeToParagon()) return new ParagonView(false, price, null, RejectionReasons.TierBlocked);
        if (price > cash) return new ParagonView(false, price, null, RejectionReasons.CannotAfford);
        return new ParagonView(true, price, null);
    }

    /// <summary>An Ability's id: its model's name, which is stable within a game build.</summary>
    internal static string AbilityIdOf(AbilityToSimulation a) => a.model?.name ?? a.ability.Id.Id.ToString();

    /// <summary>What <see cref="AbilityInputClass"/> answers when the game threw: never a class name.</summary>
    internal const string UnreadableInputClass = "?";

    /// <summary>
    /// The game's input class for the Ability's targeting mode, as its own button asks for it
    /// (<c>GetCustomInputClass(true)</c>); null or empty when the press fires it, and
    /// <see cref="UnreadableInputClass"/> when the read failed, so a failure is never taken for
    /// "no target".
    /// </summary>
    internal static string? AbilityInputClass(AbilityToSimulation a)
    {
        try
        {
            return a.GetCustomInputClass(true);
        }
        catch (Exception)
        {
            return UnreadableInputClass;
        }
    }

    /// <summary>
    /// The Ability Target an input class asks for. Class names are the <c>GetCustomInputClass</c>
    /// literals of the 58.2 interop, read statically; none has run live yet (research 07). Tower
    /// targets are the inputs that select on <c>CursorUp</c>, which Commit runs: <c>OverclockInput</c>
    /// was decoded; <c>BloodSacrificeInput</c>, <c>TechBotInput</c> and <c>TechBotUnlinkInput</c> are
    /// taken to work alike (UNVERIFIED). <c>DoorGunnerInput</c> selects on <c>CursorDown</c>, which
    /// Commit does not run, so it is <see cref="AbilityTargets.Other"/>. Anything not listed, or a
    /// class that could not be read, is <see cref="AbilityTargets.Other"/>, so an unknown mode is
    /// named rather than guessed at.
    /// </summary>
    internal static string AbilityTargetOf(string? inputClass)
    {
        if (string.IsNullOrEmpty(inputClass)) return AbilityTargets.None;
        return inputClass switch
        {
            "OverclockInput" or "BloodSacrificeInput" or "TechBotInput" or "TechBotUnlinkInput"
                => AbilityTargets.Tower,
            "RepositionTowerInput" or "DeployInput" or "SubTowerDeployInput" or "SelectPointInput"
                => AbilityTargets.Position,
            _ => AbilityTargets.Other,
        };
    }

    /// <summary>
    /// The Tower Ids the game will accept as the target, from the data its own targeting mode reads
    /// (<c>OverclockInput.Init</c> calls <c>GetCustomInputData()</c>), less the Paragons that
    /// <c>OverclockInput.CursorUp</c> refuses after the list (<c>IsParagon</c> and not
    /// <c>isParagonMode</c>). Null when the data is not Overclock's or anything fails: then only the
    /// list is missing, the Ability still works. UNVERIFIED live: that reading it outside the
    /// targeting mode has no side effects.
    /// </summary>
    private static IReadOnlyList<int>? ValidTargetsOf(UnityToSimulation bridge, AbilityToSimulation a)
    {
        try
        {
            var data = a.GetCustomInputData()?.TryCast<OverclockCIData>();
            if (data?.validTowerIds == null) return null;
            var ids = new List<int>();
            foreach (var id in data.validTowerIds.ToList())
            {
                if (!data.isParagonMode && GameAccess.FindTower(bridge, id.Id) is { IsParagon: true }) continue;
                ids.Add(id.Id);
            }
            ids.Sort();
            return ids;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string? SafeTargetInputClass(TowerToSimulation tts)
    {
        try
        {
            return tts.GetTargetTypeCustomInputClass();
        }
        catch (Exception)
        {
            return null;
        }
    }
}
