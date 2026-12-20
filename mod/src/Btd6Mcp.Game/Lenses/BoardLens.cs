using System;
using System.Collections.Generic;
using System.Globalization;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts.Simulation;
using Il2CppAssets.Scripts.Unity.Bridge;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;

namespace Btd6Mcp.Game.World;

/// <summary>
/// The <c>match</c> and <c>board</c> lenses: Cash, Lives, Round and every Tower, compactly.
/// Rounds are 0-based in the game and 1-based here (research 07): <c>GetCurrentRound() + 1</c>
/// and <c>GetEndRound() + 1</c>.
/// </summary>
public sealed partial class GameWorld
{
    private static IEnumerable<CapabilitySpec> BoardNeeds()
    {
        var common = new[]
        {
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.GetCash), 1),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.GetHealth), 0),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.GetCurrentRound), 0),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.GetEndRound), 0),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.GetAllTowers), 0),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.GetInputId), 0),
            Need.OfStatic(typeof(TimeManager), nameof(TimeManager.FastForwardActive)),
            Need.Of<TowerToSimulation>(nameof(TowerToSimulation.Def)),
            Need.Of<TowerToSimulation>(nameof(TowerToSimulation.tower)),
            Need.Of<TowerToSimulation>(nameof(TowerToSimulation.sellFor)),
            Need.Of<TowerToSimulation>(nameof(TowerToSimulation.GetUpgradeCost), 4),
            Need.Of<TowerToSimulation>(nameof(TowerToSimulation.Abilities)),
            Need.Of<Il2CppAssets.Scripts.Simulation.Towers.Tower>(nameof(Il2CppAssets.Scripts.Simulation.Towers.Tower.Position)),
        };
        yield return Spec(ProbeRunner.Lens(Lenses.Board), common);
        yield return Spec(ProbeRunner.Lens(Lenses.Match), Need.Of<InGame>(nameof(InGame.bridge)));
    }

    private MatchView? ReadMatch(ScreenView screen)
    {
        if (GameAccess.Bridge == null) return null;
        var id = "m-" + _matchNumber.ToString(CultureInfo.InvariantCulture);
        return new MatchView(id, ActionsAllowed: screen.Mode is { Flaggable: false });
    }

    private BoardView? ReadBoard()
    {
        var bridge = GameAccess.Bridge;
        if (bridge == null) return null;
        var input = GameAccess.InputId(bridge);

        var towers = new List<TowerView>();
        HeroView? hero = null;
        foreach (var tts in GameAccess.Towers(bridge))
        {
            if (tts.owner != input || tts.Def == null || tts.Def.isSubTower) continue;
            towers.Add(TowerViewOf(tts));
            if (hero == null && tts.hero != null) hero = HeroViewOf(tts, bridge, withPanel: false);
        }

        return new BoardView(
            Cash: Math.Floor(bridge.GetCash(input)),
            Lives: (int)Math.Floor(bridge.GetHealth()),
            Round: bridge.GetCurrentRound() + 1,
            LastRound: bridge.GetEndRound() + 1,
            Speed: TimeManager.FastForwardActive ? Speeds.Fast : Speeds.Normal,
            AutoStart: AutoStartOn(),
            Towers: towers,
            Hero: hero);
    }

    private static TowerView TowerViewOf(TowerToSimulation tts)
    {
        // A Hero has a Hero Level, not Tiers: the game keeps it in the model's top Tier (live, 58.2).
        var hero = tts.hero;
        var next = new double?[3];
        if (hero == null)
            for (var path = 0; path < 3; path++)
                next[path] = NextUpgradePrice(tts, path);

        var ready = new List<string>();
        var abilities = tts.Abilities;
        if (abilities != null)
            foreach (var a in abilities.ToList())
                if (a != null && !a.IsPassive && a.IsReady && a.CanUseAbility())
                    ready.Add(AbilityIdOf(a));

        return new TowerView(
            Id: tts.Id.Id,
            Type: tts.Def.baseId,
            Tiers: hero == null ? GameAccess.TiersOf(tts) : HeroTiers,
            At: GameAccess.PositionOf(tts),
            Targeting: TargetingOf(tts),
            Next: next,
            Sell: Math.Floor(tts.sellFor),
            AbilitiesReady: ready,
            ParagonDegree: tts.IsParagon ? ParagonDegreeOf(tts) : null,
            Level: hero?.level);
    }

    /// <summary>
    /// The next Tier's price on one Upgrade Path at this Difficulty, from the game's own
    /// <c>GetUpgradeCost</c>; null when the Tower's model offers no upgrade on that path.
    /// Whether it can be bought right now (Cash, Tier locks) is the <c>tower</c> lens's job.
    /// </summary>
    internal static double? NextUpgradePrice(TowerToSimulation tts, int path)
    {
        if (NextUpgradeName(tts, path) == null) return null;
        var tier = GameAccess.TierOf(tts, path) + 1;
        return Math.Round(tts.GetUpgradeCost(path, tier, -1f, false));
    }

    /// <summary>The id of the next upgrade on a path, from the Tower model's own upgrade list.</summary>
    internal static string? NextUpgradeName(TowerToSimulation tts, int path)
    {
        var def = tts.Def;
        if (def?.upgrades == null) return null;
        var model = GameAccess.MatchModel;
        foreach (var u in def.upgrades)
        {
            if (u == null || string.IsNullOrEmpty(u.upgrade)) continue;
            var upgrade = model?.GetUpgrade(u.upgrade);
            if (upgrade != null && upgrade.path == path) return u.upgrade;
        }
        return null;
    }

    internal static string TargetingOf(TowerToSimulation tts)
    {
        try
        {
            return tts.TargetType?.id ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }

    internal static int? ParagonDegreeOf(TowerToSimulation tts)
    {
        try
        {
            var mutator = tts.GetParagonDegreeMutator();
            return mutator == null ? null : mutator.degree;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Auto-start (the game's "auto play" toggle).</summary>
    private static bool AutoStartOn()
    {
        try
        {
            var profile = GameAccess.Profile;
            return profile != null && profile.inGameSettings != null && profile.inGameSettings.autoPlay;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
