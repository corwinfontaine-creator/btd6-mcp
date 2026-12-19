using System.Collections.Generic;
using System.Linq;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Core.Helpers;

/// <summary>What the <c>purchase</c> Plan needs to know about one kind of item.</summary>
/// <param name="Screen">The menu Screen whose own buy flow sells it.</param>
/// <param name="NamesKind">The <c>names(kind)</c> lens kind that lists these items live.</param>
public sealed record ShopKind(string Kind, string Screen, string Currency, string NamesKind);

/// <summary>
/// DATA, not game content (ADR 0006 is not touched): the GameObject paths and menu names the
/// Plans press, and the popup texts they expect. A layout change after a game update is a fix
/// here, found by live conformance. Only <see cref="MainMenu"/> was verified live (research 07);
/// every other value is a PLACEHOLDER until the live run pins it (research §4 Q18-21).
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

    /// <summary>MenuManager menu name to open for a menu Screen.</summary>
    public static readonly IReadOnlyDictionary<string, string> MenuForScreen = new Dictionary<string, string>
    {
        [ScreenIds.MainMenu] = MainMenu,
        [ScreenIds.MapSelect] = "MapSelectScreen",
        [ScreenIds.HeroSelect] = "HeroScreen",
        [ScreenIds.MonkeyKnowledge] = "KnowledgeMainUI",
        [ScreenIds.Store] = "StoreMenu",
        [ScreenIds.OtherMenu] = "UpgradeScreen",
    };

    public static readonly IReadOnlyDictionary<string, ShopKind> Shop = new Dictionary<string, ShopKind>
    {
        ["monkey_knowledge"] = new("monkey_knowledge", ScreenIds.MonkeyKnowledge, Currencies.KnowledgePoints, NameKinds.MonkeyKnowledge),
        ["hero"] = new("hero", ScreenIds.HeroSelect, Currencies.MonkeyMoney, NameKinds.Hero),
        ["tower"] = new("tower", ScreenIds.OtherMenu, Currencies.TowerXp, NameKinds.TowerType),
        ["upgrade"] = new("upgrade", ScreenIds.OtherMenu, Currencies.TowerXp, NameKinds.Upgrade),
        ["power"] = new("power", ScreenIds.Store, Currencies.MonkeyMoney, NameKinds.Power),
        ["insta"] = new("insta", ScreenIds.Store, Currencies.MonkeyMoney, NameKinds.InstaPack),
    };

    /// <summary>The button that selects an item in its shop.</summary>
    public static string ShopItem(string kind, string id) => $"{MenuForScreen[Shop[kind].Screen]}/Items/{id}";

    /// <summary>The shop's buy button; its text is the price the game shows for the selected item.</summary>
    public static string BuyButton(string kind) => $"{MenuForScreen[Shop[kind].Screen]}/BuyButton";

    public static string HeroButton(string hero) => $"HeroScreen/HeroList/{hero}";
    public static string HeroSkinButton(string skin) => $"HeroScreen/Skins/{skin}";
    public const string HeroConfirm = "HeroScreen/SelectButton";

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

    /// <summary>The digits of a price label ("1,500" or "Buy 3") as a number; null if none.</summary>
    public static double? ParsePrice(string? text)
    {
        if (text is null) return null;
        var digits = new System.Text.StringBuilder();
        foreach (var c in text) if (char.IsDigit(c)) digits.Append(c);
        return digits.Length == 0 ? null : double.Parse(digits.ToString(), System.Globalization.CultureInfo.InvariantCulture);
    }
}
