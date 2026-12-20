using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Testing;

/// <summary>
/// The initial world of a FakeWorld, as written in <c>protocol/scenarios/*.json</c> ("world").
/// Hand-made: every name and price here is a fixture, not game data (ADR 0006).
/// Rounds follow the game: <see cref="MatchSpec.GameRound"/> is 0-based, as GetCurrentRound().
/// </summary>
public sealed class WorldSpec
{
    public string Screen { get; set; } = ScreenIds.MainMenu;
    public PopupView? Popup { get; set; }

    /// <summary>The Mode of the Match on screen (in_match, victory, defeat).</summary>
    public ModeFacts? Mode { get; set; }

    /// <summary>Mode facts reported on a menu Screen, by Screen id: a race lobby is a flaggable one.</summary>
    public Dictionary<string, ModeFacts> LobbyModes { get; set; } = new();

    /// <summary>Lobby mode facts that appear when a menu is opened (a menu Plan that lands in a race lobby).</summary>
    public Dictionary<string, ModeFacts> LobbyOnOpen { get; set; } = new();

    public MatchSpec? Match { get; set; }

    /// <summary>The Match LoadMatch, ContinueSave and Restart create.</summary>
    public MatchSpec NewMatch { get; set; } = new();

    public List<TowerTypeSpec> TowerTypes { get; set; } = new();
    public List<TowerSpec> Towers { get; set; } = new();

    /// <summary>Rectangles of Track: placement there is refused (invalid_placement) and charges nothing.</summary>
    public List<RectSpec> Track { get; set; } = new();

    /// <summary>Frames until a Place, Upgrade, Sell or Commit callback arrives (research 07: frames later).</summary>
    public int CallbackFrames { get; set; } = 3;

    public int TransitionFrames { get; set; } = 2;
    public int LoadFrames { get; set; } = 30;

    /// <summary>Frames a pressed popup stays on screen while it animates out (live, 58.2: the CHIMPS rules popup took over 60).</summary>
    public int PopupCloseFrames { get; set; }

    /// <summary>Frames the Screen stays transitioning at the start; -1 for ever.</summary>
    public int TransitioningFrames { get; set; }

    /// <summary>The Screen stays loading at the start for this many frames; -1 for ever.</summary>
    public int LoadingFrames { get; set; }

    public List<ScriptSpec> Scripts { get; set; } = new();

    /// <summary>
    /// Menu names whose opening never settles: the game takes the name as its current menu and stays
    /// transitioning until the menus are closed (live, 58.2: <c>OpenMenu("StoreMenu")</c>, research 07).
    /// A name the game does not know behaves the same way.
    /// </summary>
    public List<string> StuckMenus { get; set; } = new();

    /// <summary>A popup that appears part-way through the first load (the Modded Client popup during the title load).</summary>
    public LoadPopupSpec? LoadPopup { get; set; }

    /// <summary>Saved Matches: Map id to the Round it was saved on (1-based, as shown).</summary>
    public Dictionary<string, int> Saves { get; set; } = new();

    public List<NameEntry> Maps { get; set; } = new() { new("Tutorial", "Monkey Meadow") };
    public List<NameEntry> Difficulties { get; set; } = new() { new("Easy", "Easy"), new("Medium", "Medium"), new("Hard", "Hard"), new("Impoppable", "Impoppable") };
    public List<NameEntry> Modes { get; set; } = new() { new("Standard", "Standard"), new("CHIMPS", "CHIMPS"), new("Deflation", "Deflation"), new("Sandbox", "Sandbox") };

    public ProfileSpec Profile { get; set; } = new();
    public List<PowerSpec> Powers { get; set; } = new();
    public List<InstaSpec> Instas { get; set; } = new();
    public List<ShelfSpec> Shelf { get; set; } = new();
    public HeroSpec? Hero { get; set; }

    /// <summary>
    /// The reason the tower lens gives for a Tier 5 another Tower of the type holds: <c>locked</c> (the
    /// game's <c>IsUpgradeLocked</c>, seen live in 58.2) or <c>tier_blocked</c> (<c>IsUpgradeBlocked</c>).
    /// </summary>
    public string Tier5TakenReason { get; set; } = "locked";

    /// <summary>
    /// The Hero the Profile has selected for new Matches (<c>ProfileModel.primaryHero</c>). The hero
    /// screen shows no select button while it shows this Hero (live, 58.2).
    /// </summary>
    public string? SelectedHero { get; set; }

    /// <summary>
    /// The Geraldo shop stock the game holds for the player. The real game keeps one whatever
    /// the Hero (found live in 58.2 with Quincy), so it shows in the Hero Panel only for Geraldo.
    /// </summary>
    public List<HeroPanelControl> GeraldoShop { get; set; } = new();

    /// <summary>Capabilities Probe reports as degraded, with the reason.</summary>
    public Dictionary<string, string> Degraded { get; set; } = new();

    /// <summary>
    /// Capabilities FakeWorld degrades by default, as GameWorld does, that this world turns on: a
    /// belief about a game build in which they work (for example <c>prim.PrimeAbility.RepositionTowerInput</c>).
    /// </summary>
    public List<string> Enabled { get; set; } = new();

    /// <summary>
    /// The player's real pointer is off the map (over the Powers menu or outside the window). Research
    /// 10 §2.1: the game enters power mode for a primed Power only in <c>CheckPrimes</c>, while the real
    /// pointer is over the map and outside the Powers menu, so a Power prime does not take.
    /// </summary>
    public bool PointerOffMap { get; set; }

    /// <summary>
    /// A grid, in World units, that a Power placed like a Tower lands on: its Tower stands at the
    /// asked point rounded to it. A stand-in for the game moving the Placement Ghost before it places
    /// (<c>TryPlace</c>'s snap to <c>lastValidPosition</c>, research 09 §2); null for no move.
    /// </summary>
    public double? PlacementSnap { get; set; }

    public double DefeatContinuePrice { get; set; } = 50;
    public int DefeatContinueLives { get; set; } = 1;
    public double SellRate { get; set; } = 0.7;

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static WorldSpec Parse(string json) => JsonSerializer.Deserialize<WorldSpec>(json, Json) ?? new WorldSpec();

    public static WorldSpec From(JsonNode? node) => node is null ? new WorldSpec() : Parse(node.ToJsonString());
}

public sealed class LoadPopupSpec
{
    /// <summary>Frames into the load when the popup appears.</summary>
    public int AfterFrames { get; set; }

    public PopupView Popup { get; set; } = new("", "", System.Array.Empty<string>());
}

public sealed class MatchSpec
{
    public string? Id { get; set; }
    public double Cash { get; set; } = 650;
    public int Lives { get; set; } = 200;

    /// <summary>0-based, as the game's GetCurrentRound(): 5 is the player's Round 6.</summary>
    public int GameRound { get; set; }

    /// <summary>0-based, as GetEndRound(): 39 is Round 40.</summary>
    public int GameEndRound { get; set; } = 39;

    /// <summary>Frames a Round lasts at normal speed; 0 ends it in the same call that starts it.</summary>
    public int RoundFrames { get; set; } = 120;

    /// <summary>Cash paid at the end of each Round.</summary>
    public double RoundCash { get; set; } = 100;

    /// <summary>Lives lost in each Round.</summary>
    public int LeakPerRound { get; set; }

    public bool RoundRunning { get; set; }
    public int? RoundFramesLeft { get; set; }
    public bool FastForward { get; set; }
    public bool AutoStart { get; set; }
    public bool Flaggable { get; set; }

    /// <summary>
    /// The Round (1-based, as shown) at whose end the Profile levels up: the game pauses the Match
    /// behind a "Level Up" page (button Next), then a Monkey Knowledge page with no Button that a
    /// player clicks through (live, 58.2). Answered, it adds one Knowledge Point.
    /// </summary>
    public int? ProfileLevelUpAfterRound { get; set; }
}

public sealed class TowerTypeSpec
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = TowerTypeKinds.Tower;
    public double Cost { get; set; }
    public bool Locked { get; set; }

    /// <summary>Prices per Upgrade Path (top, middle, bottom) per Tier 1..5.</summary>
    public double[][]? Upgrades { get; set; }

    public double? ParagonPrice { get; set; }
    public List<string> Targeting { get; set; } = new() { "First", "Last", "Close", "Strong" };
    public List<AbilitySpec> Abilities { get; set; } = new();
    public bool CanTargetPoint { get; set; }
}

public sealed class AbilitySpec
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double CooldownSec { get; set; } = 30;

    /// <summary>
    /// The share of <see cref="CooldownSec"/> a Tower bought in the Match starts cooling down with;
    /// 0 (ready at once) unless a spec names one. Per model in the game (the interop has
    /// <c>AbilityModel.startOffCooldown</c>, and <c>resetCooldownOnTierUpgrade</c>), and observed
    /// only once: live, 58.2, a freshly bought Overclock (45 s) was cooling down for 14.9 s, about a
    /// third. Whether a third holds for any other Ability is unverified.
    /// </summary>
    public double StartCooldownFraction { get; set; }

    /// <summary>
    /// Its Ability Target: one of <see cref="AbilityTargets"/>. When <see cref="InputMode"/> is set,
    /// the target is the one <see cref="AbilityInputs"/> maps that class to, as in GameWorld.
    /// </summary>
    public string Target { get => InputMode is { } c ? AbilityInputs.TargetOf(c) : _target; set => _target = value; }
    private string _target = AbilityTargets.None;

    /// <summary>The game's input class; by default the usual one for <see cref="Target"/>.</summary>
    public string? InputMode { get; set; }

    /// <summary>
    /// Tower Types the game refuses as a target (the belief: Sentries and Beast Handler pets are
    /// banned by <c>IsBanned</c>; Redeploy bans Helis and Aces, research 09b §2). Paragons are always refused.
    /// </summary>
    public List<string> BannedTargetTypes { get; set; } = new();

    /// <summary>
    /// The owning Tower is not a valid target. False for Overclock: outside Paragon mode nothing in
    /// <c>TapTowerAbilityBehavior</c> or <c>Overclock</c> compares against the owner (research 09
    /// §4), and the wiki says it can Overclock itself (research 09b §1); not yet confirmed live. True for Door Gunner, whose
    /// <c>IsBanned</c> reads <c>owner</c> (research 09 §3.7).
    /// </summary>
    public bool ExcludesOwner { get; set; }

    /// <summary>
    /// The highest Tier a target Tower may have on any path; null for no limit. Door Gunner takes
    /// Tier 4 and below only (research 09b §2).
    /// </summary>
    public int? MaxTargetTier { get; set; }

    /// <summary>
    /// For a position Ability Target: how far from its own Tower the point may be; null for anywhere
    /// placeable. Dark Knight's Darkshift is limited to its range, 53 (research 09b §2, from
    /// <c>RepositionTowerCIData.restrictPlacementRadius</c>, research 09 §3.1); Dark Champion's is not.
    /// </summary>
    public double? RangeLimit { get; set; }

    /// <summary>
    /// False to play a game build in which the mod cannot read back what the sim recorded as the
    /// target (GameWorld's <c>RecordedTargetOf</c> found nothing): the receipt then names no Tower
    /// and no point. Default true.
    /// </summary>
    public bool ReadBack { get; set; } = true;

    public string? InputModeOrDefault => InputMode ?? Target switch
    {
        AbilityTargets.Tower => "OverclockInput",
        AbilityTargets.Position => "RepositionTowerInput",
        AbilityTargets.TowerThenPosition => "RedeployInput",
        _ => null,
    };
}

public sealed class TowerSpec
{
    public int Id { get; set; }
    public string Type { get; set; } = "";
    public string Tiers { get; set; } = "0-0-0";
    public WorldPosition At { get; set; } = new(0, 0);
    public double? Invested { get; set; }
    public string Targeting { get; set; } = "First";

    /// <summary>Set for a Tower that already is a Paragon.</summary>
    public int? ParagonDegree { get; set; }
}

public sealed class RectSpec
{
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }
}

/// <summary>
/// A scripted behaviour for the n-th Actuate of one primitive (by record name, e.g. "Place"):
/// refuse it, answer late, never answer, or throw (as an IL2CPP failure in GameWorld would).
/// </summary>
public sealed class ScriptSpec
{
    public string Primitive { get; set; } = "";

    /// <summary>Which call, from 1; 0 for every call.</summary>
    public int Nth { get; set; } = 1;

    public string? Reject { get; set; }
    public int? Frames { get; set; }
    public bool Never { get; set; }
    public string? Throw { get; set; }

    /// <summary>Answer accepted without doing anything (a callback that lies).</summary>
    public bool AcceptOnly { get; set; }
}

public sealed class ProfileSpec
{
    public double MonkeyMoney { get; set; }
    public int KnowledgePoints { get; set; }
    public long Xp { get; set; }
    public List<string> OwnedKnowledge { get; set; } = new();
    public List<string> UnlockedTowers { get; set; } = new();
    public List<string> UnlockedHeroes { get; set; } = new();
    public bool AccountFlagged { get; set; }
}

public sealed class PowerSpec
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Count { get; set; }

    /// <summary>
    /// For a Power placed like a Tower (<c>PowerModel.tower</c>, research 10 §3): the Tower Type id
    /// of the Tower it places. Defaults to the Power id.
    /// </summary>
    public string? Tower { get; set; }

    /// <summary>
    /// How many more of this Power the Match itself lets the player use (<c>Simulation.GetPowerInventory</c>,
    /// whose <c>HasInventory</c> <c>CheckAndConsumePower</c> asks, research 10 §2.2); null for no cap.
    /// </summary>
    public int? MatchLeft { get; set; }
}

public sealed class InstaSpec
{
    public string Type { get; set; } = "";
    public string Tiers { get; set; } = "0-0-0";
    public int Count { get; set; }
}

/// <summary>An item a shop Screen sells through its buy button. Kind: a key of UiPaths.Shop.</summary>
public sealed class ShelfSpec
{
    public string Kind { get; set; } = "";
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double Price { get; set; }
    public bool Owned { get; set; }
}

public sealed class HeroSpec
{
    public string Type { get; set; } = "";
    public int? TowerId { get; set; }
    public int Level { get; set; } = 1;
    public double? LevelUpPrice { get; set; }
    /// <summary>
    /// The Hero's own Hero Panel controls beyond <c>level_up</c>, which every Hero has
    /// (Corvus spells, Rosalia modes, ...). Geraldo's shop comes from <see cref="WorldSpec.GeraldoShop"/>.
    /// </summary>
    public List<HeroPanelControl> Panel { get; set; } = new();
}
