using System.Collections.Generic;
using System.Linq;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Core.Helpers;

/// <summary>What the <c>purchase</c> Plan needs to know about one kind of item.</summary>
/// <param name="Screen">The menu Screen whose own buy flow sells it.</param>
/// <param name="NamesKind">The <c>names(kind)</c> lens kind that lists these items live.</param>
public sealed record ShopKind(string Kind, string Screen, string Currency, string NamesKind);

/// <summary>
/// The <c>purchase</c> Plan's <c>item.kind</c> values: exactly the MCP tool's enum
/// (protocol/schema/purchase.json), so every kind the tool offers binds.
/// </summary>
public static class PurchaseKinds
{
    public const string MonkeyKnowledge = "monkey_knowledge";
    public const string Hero = "hero";
    public const string Upgrade = "upgrade";
    public const string TowerType = "tower_type";
    public const string Power = "power";
    public const string InstaMonkey = "insta_monkey";
}

/// <summary>
/// DATA, not game content (ADR 0006 is not touched): the GameObject paths and menu names the
/// Plans press, and the popup texts they expect. A layout change after a game update is a fix
/// here, found by live conformance. <see cref="MainMenu"/> was verified live, and the hero select
/// Screen's tile path, select button path and labels were read live with <c>ui_inspect</c> (research
/// 07), but pressing a tile by its Hero's id has not been replayed live yet; the other menu names are
/// pinned from primary sources (research 07, "Menu names") and are unverified-live. Every shop, skin
/// and defeat button path is still a PLACEHOLDER: GameWorld
/// reports those capabilities degraded (<see cref="CapabilityNames"/>) until a live run pins them.
/// FakeWorld serves exactly these paths.
/// </summary>
public static class UiPaths
{
    public const string MainMenu = "MainMenuUi";

    /// <summary>
    /// The title screen's START button. A reserved path, not a GameObject path: GameWorld answers it
    /// with <c>TitleScreen.OnPlayButtonClicked()</c>, the handler START itself runs (research 07).
    /// </summary>
    public const string TitleStart = "title:start";

    /// <summary>
    /// The game's menu name (<c>MenuManager.GetCurrentMenuName()</c>, <c>SceneNames.*</c>) for a menu
    /// Screen. Sources: research 07, "Menu names". The screen lens maps exactly these names back.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> MenuForScreen = new Dictionary<string, string>
    {
        [ScreenIds.MainMenu] = MainMenu,
        [ScreenIds.MapSelect] = "MapSelectUI",
        [ScreenIds.DifficultySelect] = "DifficultySelectUI",
        [ScreenIds.ModeSelect] = "ModeSelectUI",
        [ScreenIds.HeroSelect] = "HeroDetailsUI",
        [ScreenIds.MonkeyKnowledge] = "KnowledgeMainUI",
        [ScreenIds.Store] = "StoreUI",
        [ScreenIds.OtherMenu] = "TowerUpgradesUI",
    };

    /// <summary>
    /// The menu Screens a Plan may open by name: those a primary source opens from the main menu with
    /// <c>MenuManager.OpenMenu(name, null, false)</c> and no menu data (knowledge-dumper, Dec 2026).
    /// ModeSelectUI is opened there only after the Map and Difficulty are picked, so it is not listed.
    /// GameWorld reports <see cref="CapabilityNames.OpenMenu"/> degraded for every other Screen.
    /// </summary>
    public static readonly IReadOnlyList<string> OpenableScreens = new[] { ScreenIds.HeroSelect, ScreenIds.MonkeyKnowledge };

    /// <summary>The Screen of an exact menu name, or null when the name is not one of <see cref="MenuForScreen"/>.</summary>
    public static string? ScreenOfMenuName(string? menuName)
    {
        foreach (var (screen, name) in MenuForScreen)
            if (name == menuName) return screen;
        return null;
    }

    public static readonly IReadOnlyDictionary<string, ShopKind> Shop = new Dictionary<string, ShopKind>
    {
        [PurchaseKinds.MonkeyKnowledge] = new(PurchaseKinds.MonkeyKnowledge, ScreenIds.MonkeyKnowledge, Currencies.KnowledgePoints, NameKinds.MonkeyKnowledge),
        [PurchaseKinds.Hero] = new(PurchaseKinds.Hero, ScreenIds.HeroSelect, Currencies.MonkeyMoney, NameKinds.Hero),
        [PurchaseKinds.TowerType] = new(PurchaseKinds.TowerType, ScreenIds.OtherMenu, Currencies.TowerXp, NameKinds.TowerType),
        [PurchaseKinds.Upgrade] = new(PurchaseKinds.Upgrade, ScreenIds.OtherMenu, Currencies.TowerXp, NameKinds.Upgrade),
        [PurchaseKinds.Power] = new(PurchaseKinds.Power, ScreenIds.Store, Currencies.MonkeyMoney, NameKinds.Power),
        [PurchaseKinds.InstaMonkey] = new(PurchaseKinds.InstaMonkey, ScreenIds.Store, Currencies.MonkeyMoney, NameKinds.InstaPack),
    };

    /// <summary>The button that selects an item in its shop.</summary>
    public static string ShopItem(string kind, string id) => $"{MenuForScreen[Shop[kind].Screen]}/Items/{id}";

    /// <summary>The shop's buy button; its text is the price the game shows for the selected item.</summary>
    public static string BuyButton(string kind) => $"{MenuForScreen[Shop[kind].Screen]}/BuyButton";

    /// <summary>PressButton path prefix that names a hero select tile by its Hero's tower id.</summary>
    public const string HeroTilePrefix = "hero:";

    /// <summary>
    /// A Hero's tile on the hero select Screen. A reserved path, not a GameObject path: every tile is
    /// <c>.../SelectHero/Heroes/HeroBtn(Clone)</c> with a price for a label (live, 58.2), so GameWorld
    /// finds the tile through the game's own <c>HeroUpgradeDetails.heroButtons</c> by
    /// <c>HeroButton.HeroId</c> and presses that tile's own button.
    /// </summary>
    public static string HeroTile(string hero) => HeroTilePrefix + hero;

    /// <summary>A skin button. A PLACEHOLDER: not pinned live, so <see cref="CapabilityNames.HeroSkin"/> is degraded.</summary>
    public static string HeroSkinButton(string skin) => $"HeroDetailsUI/Skins/{skin}";

    /// <summary>
    /// The detail panel's select button for the Hero whose tile was pressed (live, 58.2). Its label is
    /// <see cref="HeroSelectLabel"/>, or <see cref="HeroSelectedLabel"/> when that Hero already is the
    /// selected one and pressing is not needed.
    /// </summary>
    public const string HeroConfirm = "/Canvas/HeroDetailsScreen/HeroSelectCosts/SelectHero";

    public const string HeroSelectLabel = "Select";
    public const string HeroSelectedLabel = "Selected";

    public const string FreeplayButton = "VictoryScreen/FreePlayButton";

    /// <summary>The defeat Screen's Monkey Money continue; its text is the price shown.</summary>
    public const string DefeatContinueButton = "DefeatScreen/ContinueButton";

    /// <summary>
    /// A button of the top popup, by its label. A reserved path, not a GameObject path: GameWorld
    /// answers <c>popup:&lt;label&gt;</c> by pressing the top popup's button with that label.
    /// </summary>
    public static string PopupButton(string label) => $"popup:{label}";

    /// <summary>Labels of a Purchase confirmation popup's "yes" button, in order of preference.</summary>
    public static readonly IReadOnlyList<string> ConfirmLabels = new[] { "Yes", "OK", "Buy", "Confirm" };

    /// <summary>
    /// Popups that are decisions about the player's account. No Plan presses one on its own:
    /// they surface as unexpected_popup (with <c>accountDecision: true</c>), and press_popup presses
    /// one only with <c>userDecision: true</c>, after the user chose the button (research 07).
    /// </summary>
    public static readonly IReadOnlyList<string> AccountDecisionPopups = new[] { "Modded Client" };

    public static bool IsAccountDecision(PopupView popup) => AccountDecisionPopups.Contains(popup.Title);

    /// <summary>The title the mod gives the Profile level-up overlay's first page (/LevelUpCanvas/LevelUpScreen, button Next).</summary>
    public const string LevelUpPage = "Level Up";

    /// <summary>
    /// Titles the mod gives the level-up overlay's pages that have no Button: a player clicks anywhere
    /// on them (live, 58.2: "1 Monkey Knowledge Point!" after Next). GameWorld reports each with the one
    /// button <see cref="TapThroughButton"/> and answers it with the page's own click handler
    /// (<c>LevelUpKnowledgeScreen.OnClick</c>, <c>LevelUpMonkeyMoneyScreen.OnClick</c>), which needs
    /// <see cref="CapabilityNames.LevelUpPages"/>.
    /// </summary>
    public const string KnowledgePointPage = "Monkey Knowledge Point";

    /// <inheritdoc cref="KnowledgePointPage"/>
    public const string MonkeyMoneyPage = "Level Up Monkey Money";

    /// <summary>The button the mod names on a page a player clicks through.</summary>
    public const string TapThroughButton = "Continue";

    public static readonly IReadOnlyList<string> TapThroughPages = new[] { KnowledgePointPage, MonkeyMoneyPage };

    public static bool IsTapThrough(PopupView popup) => TapThroughPages.Contains(popup.Title);

    /// <summary>The digits of a price label ("1,500" or "Buy 3") as a number; null if none.</summary>
    public static double? ParsePrice(string? text)
    {
        if (text is null) return null;
        var digits = new System.Text.StringBuilder();
        foreach (var c in text) if (char.IsDigit(c)) digits.Append(c);
        return digits.Length == 0 ? null : double.Parse(digits.ToString(), System.Globalization.CultureInfo.InvariantCulture);
    }
}
