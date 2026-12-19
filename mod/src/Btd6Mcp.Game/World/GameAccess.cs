using System;
using System.Collections.Generic;
using System.Globalization;
using BTD_Mod_Helper.Extensions;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts.Models;
using Il2CppAssets.Scripts.Models.Profile;
using Il2CppAssets.Scripts.Unity;
using Il2CppAssets.Scripts.Unity.Bridge;
using Il2CppAssets.Scripts.Unity.Menu;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using UVector2 = UnityEngine.Vector2;

namespace Btd6Mcp.Game.World;

/// <summary>
/// Guarded access to the game's singletons, shared by every lens and primitive. Main thread only.
/// Nothing here caches an IL2CPP object between calls (ADR 0003): every getter reads the
/// singleton again, and Towers are found again by Tower Id.
/// </summary>
internal static class GameAccess
{
    /// <summary>The Match's bridge, or null outside a Match or while it loads.</summary>
    public static UnityToSimulation? Bridge
    {
        get
        {
            var inGame = InGame.instance;
            if (inGame == null) return null;
            return inGame.bridge;
        }
    }

    /// <summary>The bridge, or throws <see cref="NotInMatch"/>. For primitives, which the Plan only issues in a Match.</summary>
    public static UnityToSimulation RequireBridge() =>
        Bridge ?? throw new NotInMatch();

    public static InGame RequireInGame() =>
        InGame.instance ?? throw new NotInMatch();

    public static int InputId(UnityToSimulation bridge) => bridge.GetInputId();

    public static GameModel? MatchModel => Bridge?.Model;

    /// <summary>The menus' model (Game.instance.model), available once the game has loaded.</summary>
    public static GameModel? MenuModel
    {
        get
        {
            var game = Il2CppAssets.Scripts.Unity.Game.instance;
            return game == null ? null : game.model;
        }
    }

    /// <summary>
    /// The Profile, or null while it is not loaded. On the title screen the player object exists
    /// before its data does, and Mod Helper's IsAccountFlagged throws there (research 07), so
    /// every Profile read goes through this guard.
    /// </summary>
    public static ProfileModel? Profile
    {
        get
        {
            try
            {
                var game = Il2CppAssets.Scripts.Unity.Game.instance;
                if (game == null) return null;
                if (MenuManager.instance == null) return null;
                var player = game.playerService == null ? null : game.GetBtd6Player();
                if (player == null) return null;
                return player.Data;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    /// <summary>IsAccountFlagged, or null when the Profile is not loaded.</summary>
    public static bool? AccountFlagged
    {
        get
        {
            if (Profile == null) return null;
            try
            {
                return Il2CppAssets.Scripts.Unity.Game.instance.IsAccountFlagged();
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Mod Helper's CanGetFlagged (ADR 0005). Fails closed: if the session data cannot be read,
    /// the answer is true, so the gate refuses Actions rather than risk the account.
    /// </summary>
    public static bool Flaggable
    {
        get
        {
            try
            {
                var game = Il2CppAssets.Scripts.Unity.Game.instance;
                if (game == null) return true;
                return game.CanGetFlagged();
            }
            catch (Exception)
            {
                return true;
            }
        }
    }

    /// <summary>All Towers of the Match, as a managed list read this frame.</summary>
    public static List<TowerToSimulation> Towers(UnityToSimulation bridge)
    {
        var result = new List<TowerToSimulation>();
        var all = bridge.GetAllTowers();
        if (all == null) return result;
        foreach (var tts in all.ToList())
        {
            if (tts == null || tts.destroyed) continue;
            result.Add(tts);
        }
        return result;
    }

    /// <summary>The Tower with this Tower Id, looked up again now; null if there is none.</summary>
    public static TowerToSimulation? FindTower(UnityToSimulation bridge, int towerId)
    {
        foreach (var tts in Towers(bridge))
            if (tts.Id.Id == towerId)
                return tts;
        return null;
    }

    /// <summary>The Tower's World Position: the simulation's own 2D position, not Unity's 3D one (research 07 trap).</summary>
    public static WorldPosition PositionOf(TowerToSimulation tts)
    {
        var p = tts.tower.Position;
        return new WorldPosition(Round2(p.X), Round2(p.Y));
    }

    public static string TiersOf(TowerToSimulation tts)
    {
        var tiers = tts.Def.tiers;
        int Tier(int i) => tiers != null && tiers.Length > i ? tiers[i] : 0;
        return string.Create(CultureInfo.InvariantCulture, $"{Tier(0)}-{Tier(1)}-{Tier(2)}");
    }

    public static int TierOf(TowerToSimulation tts, int path)
    {
        var tiers = tts.Def.tiers;
        return tiers != null && tiers.Length > path ? tiers[path] : 0;
    }

    public static UVector2 ToVector(WorldPosition at) => new((float)at.X, (float)at.Y);

    public static double Round2(double v) => Math.Round(v, 2);

    /// <summary>
    /// Folds a name for comparison: lower case, no spaces or punctuation. Name resolution proper
    /// is Core's NameResolver; this only lets a primitive match the exact id it was given.
    /// </summary>
    public static string Fold(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var chars = new List<char>(s.Length);
        foreach (var c in s)
            if (char.IsLetterOrDigit(c)) chars.Add(char.ToLowerInvariant(c));
        return new string(chars.ToArray());
    }

    /// <summary>The game's display name for a localisation key, or the key itself.</summary>
    public static string Localize(string? key)
    {
        if (string.IsNullOrEmpty(key)) return "";
        try
        {
            var loc = Il2CppAssets.Scripts.Unity.Game.instance?.GetLocalizationManager();
            if (loc != null && loc.textTable != null && loc.textTable.ContainsKey(key))
                return loc.textTable[key];
        }
        catch (Exception)
        {
            // Fall back to the key.
        }
        return key;
    }
}

/// <summary>A primitive arrived while no Match is loaded. Turned into a rejected receipt.</summary>
internal sealed class NotInMatch : Exception
{
    public NotInMatch() : base("No Match is loaded (InGame.instance or its bridge is null).") { }
}
