using System;
using System.IO;
using BTD_Mod_Helper;
using Btd6Mcp.Game.World;
using Il2CppAssets.Scripts.Models;
using Il2CppAssets.Scripts.Models.Towers;
using Il2CppAssets.Scripts.Simulation.Bloons;
using Il2CppAssets.Scripts.Simulation.Towers;
using Il2CppAssets.Scripts.Simulation.Towers.Behaviors.Abilities;
using MelonLoader;
using MelonLoader.Utils;

[assembly: MelonInfo(typeof(Btd6Mcp.Game.ModEntry), "btd6-mcp", "0.1.0", "btd6-mcp contributors")]
[assembly: MelonGame("Ninja Kiwi", "BloonsTD6")]

namespace Btd6Mcp.Game;

/// <summary>
/// The composition root (design §1.1). <see cref="OnApplicationStart"/> builds the world and the
/// frame host and hands them to Core's <see cref="Btd6Mcp.Core.ModCore"/> (whose Dispatcher wraps
/// the world in GatedWorld) through <see cref="CoreRuntime"/>, which starts the Endpoint with
/// connection.json in <c>&lt;game&gt;/UserData/btd6-mcp</c>; <see cref="OnUpdate"/> ticks Core with a
/// 4 ms budget; Mod Helper's hooks append events to Core's Journal; quitting stops the Endpoint.
/// </summary>
public sealed class ModEntry : BloonsTD6Mod
{
    private static readonly TimeSpan TickBudget = TimeSpan.FromMilliseconds(4);

    /// <summary>The game build this mod release was written and checked against (hello.worksOn).</summary>
    private const string WorksOn = "58.2";
    private const string ModVersion = "0.1.0";

    private GameWorld? _world;
    private MelonFrameHost? _frames;
    private CoreRuntime? _core;

    /// <summary>The last Round started, 1-based, so RoundEnded names the Round that ended.</summary>
    private int? _roundRunning;

    private static void Log(string message) => MelonLogger.Msg("[btd6-mcp] " + message);

    public override void OnApplicationStart()
    {
        try
        {
            _frames = new MelonFrameHost(Log);
            var frames = _frames;
            var connectionDir = Path.Combine(MelonEnvironment.UserDataDirectory, "btd6-mcp");
            GameWorld.TryUnproven = File.Exists(Path.Combine(connectionDir, GameWorld.TryUnprovenFile));
            if (GameWorld.TryUnproven)
                Log("try-unproven is set: Ability Targets and Power input classes built but not yet proven live are switched on for a live conformance run");
            _world = new GameWorld(() => frames.Frame, Log);
            Directory.CreateDirectory(connectionDir);
            var info = new Btd6Mcp.Core.Dispatch.HostInfo(ModVersion, GameVersion(), ModHelperVersion(), WorksOn,
                "s-" + Guid.NewGuid().ToString("N").Substring(0, 12), GameWorld.TryUnproven);
            _core = CoreRuntime.Start(_world, _frames, connectionDir, info, CurrentRound, Log);
            Log("started; connection directory " + connectionDir);
        }
        catch (Exception e)
        {
            MelonLogger.Error("[btd6-mcp] failed to start: " + e);
        }
    }

    public override void OnUpdate()
    {
        _frames?.OnUpdate();
        try
        {
            _core?.Tick(TickBudget);
        }
        catch (Exception e)
        {
            MelonLogger.Error("[btd6-mcp] tick: " + e);
        }
    }

    public override void OnApplicationQuit() => Stop();

    private void Stop()
    {
        try
        {
            _core?.Stop();
        }
        catch (Exception e)
        {
            MelonLogger.Error("[btd6-mcp] stop: " + e);
        }
        _core = null;
    }

    // ---------------------------------------------------------------- Mod Helper hooks → Journal

    private void Report(Action<IJournalSink> append)
    {
        if (_core == null) return;
        try
        {
            append(_core);
        }
        catch (Exception e)
        {
            MelonLogger.Error("[btd6-mcp] journal: " + e);
        }
    }

    private static string GameVersion()
    {
        try
        {
            return UnityEngine.Application.version ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }

    /// <summary>
    /// The Mod Helper release, as its own melon declares it (MelonInfo). The assembly version is
    /// "1.0.0" whatever the release, so it is only the last resort, after the informational version.
    /// </summary>
    private static string ModHelperVersion()
    {
        try
        {
            foreach (var melon in MelonBase.RegisteredMelons)
            {
                var name = melon?.Info?.Name ?? "";
                if (name.IndexOf("Mod Helper", StringComparison.OrdinalIgnoreCase) >= 0 && !string.IsNullOrEmpty(melon!.Info.Version))
                    return melon.Info.Version;
            }
        }
        catch (Exception)
        {
            // Fall through to the assembly.
        }
        try
        {
            var assembly = typeof(BTD_Mod_Helper.ModHelper).Assembly;
            var informational = (System.Reflection.AssemblyInformationalVersionAttribute?)Attribute.GetCustomAttribute(
                assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute));
            var version = informational?.InformationalVersion;
            if (!string.IsNullOrEmpty(version)) return version.Split('+')[0];
            return assembly.GetName().Version?.ToString(3) ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }

    private static int CurrentRound()
    {
        var bridge = GameAccess.Bridge;
        return bridge == null ? 0 : bridge.GetCurrentRound() + 1;
    }

    public override void OnMatchStart()
    {
        _roundRunning = null;
        _world?.OnMatchStarted();
        Report(j => j.MatchStarted());
    }

    public override void OnRestart()
    {
        _roundRunning = null;
        _world?.OnMatchStarted();
        Report(j => j.MatchRestarted());
    }

    public override void OnMatchEnd()
    {
        _roundRunning = null;
        _world?.OnMatchEnded();
        Report(j => j.MatchQuit());
    }

    public override void OnRoundStart()
    {
        var round = CurrentRound();
        _roundRunning = round;
        Report(j => j.RoundStarted(round));
    }

    public override void OnRoundEnd()
    {
        var round = _roundRunning ?? CurrentRound();
        _roundRunning = null;
        Report(j => j.RoundEnded(round));
    }

    public override void OnVictory() => Report(j => j.Victory());

    public override void OnDefeat() => Report(j => j.Defeat());

    public override void PostBloonLeaked(Bloon bloon)
    {
        var layers = 1;
        try
        {
            layers = Math.Max(1, bloon.bloonModel.layerNumber);
        }
        catch (Exception)
        {
            // Keep 1.
        }
        Report(j => j.Leaked(layers));
    }

    public override void OnTowerPlaced(Tower tower)
    {
        var id = tower.Id.Id;
        var type = tower.towerModel?.baseId ?? "";
        Report(j => j.TowerPlaced(id, type));
    }

    public override void OnTowerUpgraded(Tower tower, string upgradeName, TowerModel newBaseTowerModel)
    {
        var id = tower.Id.Id;
        var model = newBaseTowerModel ?? tower.towerModel;
        if (model != null && model.IsHero())
        {
            var level = model.tier;
            Report(j => j.HeroLevelled(id, level));
            return;
        }
        var tiers = model == null ? "" : ProfileTiers(model);
        Report(j => j.TowerUpgraded(id, tiers));
    }

    public override void OnTowerSold(Tower tower, float amount)
    {
        var id = tower.Id.Id;
        var refund = Math.Floor(amount);
        Report(j => j.TowerSold(id, refund));
    }

    public override void OnAbilityCast(Ability ability)
    {
        var towerId = ability.tower?.Id.Id ?? 0;
        var name = ability.abilityModel?.name ?? "";
        Report(j => j.AbilityCast(towerId, name));
    }

    private static string ProfileTiers(TowerModel model)
    {
        var t = model.tiers;
        int T(int i) => t != null && t.Length > i ? t[i] : 0;
        return $"{T(0)}-{T(1)}-{T(2)}";
    }
}
