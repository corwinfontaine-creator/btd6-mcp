using System;
using System.Collections.Generic;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Helpers;
using Il2CppAssets.Scripts;
using Il2CppAssets.Scripts.Unity.Menu;
using Il2CppAssets.Scripts.Unity.Scenes;
using Il2CppAssets.Scripts.Unity.UI_New;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using Il2CppAssets.Scripts.Unity.UI_New.LevelUp;
using Il2CppAssets.Scripts.Unity.UI_New.Popups;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Btd6Mcp.Game.World;

/// <summary>
/// The <c>screen</c> lens: which Screen the player is on, whether it is settling, any open popup
/// with its text and buttons, and the Mode facts the ActionGate keys on. Read on every response,
/// so it never throws: anything unreadable becomes <c>loading</c>.
///
/// Popups are reported, never pressed. That includes Ninja Kiwi's "Modded Client" popup on the
/// first modded launch (research 07): it is the player's decision about their account.
/// </summary>
public sealed partial class GameWorld
{
    private static IEnumerable<CapabilitySpec> ScreenNeeds()
    {
        yield return Spec(ProbeRunner.Lens(Lenses.Screen),
            Need.OfStatic(typeof(UnityEngine.Object), nameof(UnityEngine.Object.FindObjectOfType)),
            Need.Of<TitleScreen>(nameof(TitleScreen.OnPlayButtonClicked), 0),
            Need.Of<MenuManager>(nameof(MenuManager.instance)),
            Need.Of<MenuManager>(nameof(MenuManager.IsTransitioning)),
            Need.Of<MenuManager>(nameof(MenuManager.GetCurrentMenuName), 0),
            Need.Of<PopupScreen>(nameof(PopupScreen.AllActivePopups), 0),
            Need.Of<Popup>(nameof(Popup.title)),
            Need.Of<Popup>(nameof(Popup.body)),
            Need.Of<InGame>(nameof(InGame.bridge)),
            Need.Of<InGame>(nameof(InGame.matchWon)),
            Need.Of<InGame>(nameof(InGame.MatchLost)),
            Need.Of<InGame>(nameof(InGame.SelectedMap)),
            Need.Of<InGame>(nameof(InGame.SelectedDifficulty)),
            Need.Of<InGame>(nameof(InGame.SelectedMode)),
            Need.Of<UI>(nameof(UI.isLoadingGame)),
            Need.Of<Il2CppAssets.Scripts.Unity.Bridge.UnityToSimulation>(
                nameof(Il2CppAssets.Scripts.Unity.Bridge.UnityToSimulation.AreRoundsActive), 0));
    }

    internal ScreenView ReadScreen()
    {
        try
        {
            return ReadScreenUnguarded();
        }
        catch (Exception e)
        {
            _log("screen lens: " + e.GetType().Name + ": " + e.Message);
            return new ScreenView(ScreenIds.Loading, Loading: true, Mode: MenuModeFacts());
        }
    }

    private ScreenView ReadScreenUnguarded()
    {
        var game = Il2CppAssets.Scripts.Unity.Game.instance;
        var menus = MenuManager.instance;
        var popup = ReadPopup();

        if (game == null)
            return new ScreenView(ScreenIds.Loading, Loading: true, Popup: popup);
        if (menus == null)
            // The title screen comes up before the menu system and the Profile (research 07).
            return new ScreenView(ScreenIds.Title, Popup: popup, Mode: MenuModeFacts());

        var transitioning = menus.IsTransitioning;
        var loadingGame = UI.instance != null && UI.instance.isLoadingGame;

        var inGame = InGame.instance;
        if (inGame != null)
        {
            var bridge = inGame.bridge;
            if (bridge == null || !inGame.matchStarted && loadingGame)
                return new ScreenView(ScreenIds.Loading, Transitioning: transitioning, Loading: true, Popup: popup, Mode: MenuModeFacts());

            var mode = MatchModeFacts(inGame);
            if (inGame.matchWon || inGame.waitingForVictoryScreen)
                return new ScreenView(ScreenIds.Victory, Transitioning: transitioning, Loading: loadingGame, Popup: popup, Mode: mode);
            if (inGame.MatchLost)
                return new ScreenView(ScreenIds.Defeat, Transitioning: transitioning, Loading: loadingGame, Popup: popup, Mode: mode);

            var phase = bridge.AreRoundsActive() ? MatchPhases.RoundRunning : MatchPhases.BetweenRounds;
            return new ScreenView(ScreenIds.InMatch, phase, transitioning, loadingGame, popup, mode);
        }

        if (TitleScreenObject() != null)
            // The title screen (START): MenuManager already exists but has no current menu name
            // (live, 58.2), so the name mapping would say loading. The Modded Client popup on it is
            // reported through the popup field. Checked outside a Match only, to keep FindObjectOfType
            // off the in-Match frames.
            return new ScreenView(ScreenIds.Title, Transitioning: transitioning, Popup: popup, Mode: MenuModeFacts());

        if (loadingGame)
            return new ScreenView(ScreenIds.Loading, Transitioning: transitioning, Loading: true, Popup: popup, Mode: MenuModeFacts());

        var menuName = menus.GetCurrentMenuName();
        return new ScreenView(ScreenOfMenu(menuName), Transitioning: transitioning, Popup: popup, Mode: MenuModeFacts());
    }

    /// <summary>The live title screen, or null once START has left it.</summary>
    internal static TitleScreen? TitleScreenObject()
    {
        var title = UnityEngine.Object.FindObjectOfType<TitleScreen>();
        return title != null && title.gameObject.activeInHierarchy ? title : null;
    }

    /// <summary>
    /// Maps the game's menu name to a Screen id: the pinned names of <see cref="UiPaths.MenuForScreen"/>
    /// exactly (research 07, "Menu names"; only "MainMenuUi" verified live). Nothing matches by
    /// substring any more: "StoreMenu", a name the game never settled on, read as the store (live, 58.2).
    /// Any other menu is other_menu; the title and splash scenes are the title screen.
    /// </summary>
    internal static string ScreenOfMenu(string? menuName)
    {
        if (string.IsNullOrEmpty(menuName)) return ScreenIds.Loading;
        if (UiPaths.ScreenOfMenuName(menuName) is { } screen && screen != ScreenIds.OtherMenu) return screen;
        if (menuName == SceneNames.TitleScreenUI || menuName == SceneNames.NinjaKiwiSplashUI) return ScreenIds.Title;
        return ScreenIds.OtherMenu;
    }

    private static ModeFacts MatchModeFacts(InGame inGame) => new(
        inGame.SelectedMap ?? "",
        inGame.SelectedDifficulty ?? "",
        inGame.SelectedMode ?? "",
        GameAccess.Flaggable,
        GameAccess.AccountFlagged,
        MapName: MapDisplayName(inGame.SelectedMap),
        EventName: EventName());

    /// <summary>The Map's localised display name, or null when the game has no text for its id.</summary>
    private static string? MapDisplayName(string? map)
    {
        if (string.IsNullOrEmpty(map)) return null;
        var shown = GameAccess.Localize(map);
        return shown == map ? null : shown;
    }

    /// <summary>
    /// The event's name for a race or challenge Match (the session's DailyChallengeModel name);
    /// null for an ordinary Match or when it cannot be read. Boss, CT and Odyssey names are not read
    /// yet: live conformance must confirm which model carries them.
    /// </summary>
    private static string? EventName()
    {
        try
        {
            var name = InGameData.CurrentGame?.dcModel?.name;
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Mode facts outside a Match. CanGetFlagged reads session data (race, public co-op and
    /// Odyssey lobbies count), so the gate sees it on menu Screens too; Map, Difficulty and Mode
    /// are whatever the menus have selected so far.
    /// </summary>
    private static ModeFacts? MenuModeFacts()
    {
        if (Il2CppAssets.Scripts.Unity.Game.instance == null) return null;
        string map = "", difficulty = "", mode = "";
        try
        {
            var data = InGameData.CurrentGame;
            if (data != null)
            {
                map = data.selectedMap ?? "";
                difficulty = data.selectedDifficulty ?? "";
                mode = data.selectedMode ?? "";
            }
        }
        catch (Exception)
        {
            // Not set up yet.
        }
        return new ModeFacts(map, difficulty, mode, GameAccess.Flaggable, GameAccess.AccountFlagged,
            MapName: MapDisplayName(map), EventName: EventName());
    }

    // ---------------------------------------------------------------- popups

    /// <summary>The top open popup: its title, its body and the labels of its active buttons.</summary>
    private static PopupView? ReadPopup()
    {
        var screen = PopupScreen.instance;
        if (screen == null) return null;
        Popup? top = null;
        foreach (var p in screen.AllActivePopups().ToList())
            if (p != null && p.gameObject.activeInHierarchy)
                top = p;
        if (top == null) return ReadOverlay();

        var title = TextOf(top.title);
        var body = TextOf(top.body);
        var texts = new List<string>();
        if (title.Length == 0 || body.Length == 0)
            foreach (var t in top.GetComponentsInChildren<TMP_Text>(false))
            {
                var s = TextOf(t);
                if (s.Length > 0) texts.Add(s);
            }
        if (title.Length == 0 && texts.Count > 0) { title = texts[0]; texts.RemoveAt(0); }
        if (body.Length == 0) body = string.Join("\n", texts);

        var buttons = new List<string>();
        foreach (var b in PopupButtons(top.gameObject))
            buttons.Add(LabelOf(b));
        return new PopupView(title, body, buttons);
    }

    /// <summary>The active, interactable buttons inside a popup, in hierarchy order.</summary>
    internal static List<Button> PopupButtons(GameObject popup)
    {
        var result = new List<Button>();
        foreach (var b in popup.GetComponentsInChildren<Button>(false))
            if (b != null && b.gameObject.activeInHierarchy)
                result.Add(b);
        return result;
    }

    /// <summary>The topmost open popup's GameObject (PopupScreen first, then a full-screen overlay), or null.</summary>
    internal static GameObject? TopPopupObject() => TopPopupScreenObject() ?? OverlayNow()?.Go;

    /// <summary>The topmost popup PopupScreen shows, or null.</summary>
    private static GameObject? TopPopupScreenObject()
    {
        var screen = PopupScreen.instance;
        if (screen == null) return null;
        GameObject? top = null;
        foreach (var p in screen.AllActivePopups().ToList())
            if (p != null && p.gameObject.activeInHierarchy)
                top = p.gameObject;
        return top;
    }

    /// <summary>
    /// A full-screen overlay outside PopupScreen that blocks a Match until a player answers it:
    /// its root, the title the mod gives it, and, for a page with no Button, the page's own click
    /// handler, which a player's click anywhere on it runs.
    /// </summary>
    internal sealed record Overlay(GameObject Go, string Title, Action? ClickThrough);

    /// <summary>The Profile level-up overlay's canvas (live, 58.2).</summary>
    private const string LevelUpCanvas = "LevelUpCanvas";

    /// <summary>
    /// The canvas the "1 Monkey Knowledge Point!" page lives on (live, 58.2): it is not under
    /// /LevelUpCanvas but a canvas of its own, /LevelUpKnowledgeUnlockCanvas/LevelUpKnowledgeUnlockScreen,
    /// with one full-screen Button named "Click".
    /// </summary>
    private const string KnowledgeUnlockCanvas = "LevelUpKnowledgeUnlockCanvas";

    /// <summary>
    /// The Profile level-up overlay, as the game shows it mid-Match (live, 58.2): a rank-up showed
    /// /LevelUpCanvas/LevelUpScreen with one button (NextBtn); after Next, a "1 Monkey Knowledge
    /// Point!" page with no Button that a player clicks anywhere to close, while the Match stays
    /// paused behind it. Each page is a <c>GameMenu</c>: <c>LevelUpScreen</c>,
    /// <c>LevelUpKnowledgeScreen</c> and <c>LevelUpMonkeyMoneyScreen</c> (the last two expose
    /// <c>OnClick()</c>, the click-through handler; interop of 58.2), and <c>TowerUnlockScreen</c>.
    /// A page of the canvas the mod knows no handler for is still reported, with the buttons it shows
    /// (none, if it has none), so nothing is pressed on a guess.
    /// </summary>
    internal static Overlay? OverlayNow()
    {
        var unlock = GameObject.Find(KnowledgeUnlockCanvas);
        if (unlock != null && unlock.activeInHierarchy)
        {
            var kpage = unlock.GetComponentInChildren<LevelUpKnowledgeScreen>(false);
            if (kpage != null && kpage.gameObject.activeInHierarchy)
                return new Overlay(kpage.gameObject, UiPaths.KnowledgePointPage, () => kpage.OnClick());
            var screen = GameObject.Find(KnowledgeUnlockCanvas + "/LevelUpKnowledgeUnlockScreen");
            if (screen != null && screen.activeInHierarchy)
                return new Overlay(screen, UiPaths.KnowledgePointPage, null); // its "Click" Button answers it
        }
        var canvas = GameObject.Find(LevelUpCanvas);
        if (canvas == null || !canvas.activeInHierarchy) return null;
        var knowledge = canvas.GetComponentInChildren<LevelUpKnowledgeScreen>(false);
        if (knowledge != null && knowledge.gameObject.activeInHierarchy)
            return new Overlay(knowledge.gameObject, UiPaths.KnowledgePointPage, () => knowledge.OnClick());
        var money = canvas.GetComponentInChildren<LevelUpMonkeyMoneyScreen>(false);
        if (money != null && money.gameObject.activeInHierarchy)
            return new Overlay(money.gameObject, UiPaths.MonkeyMoneyPage, () => money.OnClick());
        var levelUp = canvas.GetComponentInChildren<LevelUpScreen>(false);
        if (levelUp != null && levelUp.gameObject.activeInHierarchy)
            return new Overlay(levelUp.gameObject, UiPaths.LevelUpPage, null);
        var seen = GameObject.Find(LevelUpCanvas + "/LevelUpScreen"); // the path seen live
        if (seen != null && seen.activeInHierarchy)
            return new Overlay(seen, UiPaths.LevelUpPage, null);
        var page = canvas.GetComponentInChildren<GameMenu>(false);
        if (page != null && page.gameObject.activeInHierarchy)
            return new Overlay(page.gameObject, UiPaths.LevelUpPage, null);
        return null;
    }

    private static PopupView? ReadOverlay()
    {
        if (OverlayNow() is not { } overlay) return null;
        var texts = new List<string>();
        foreach (var t in overlay.Go.GetComponentsInChildren<TMP_Text>(false))
        {
            var s = TextOf(t);
            if (s.Length > 0) texts.Add(s);
        }
        var buttons = new List<string>();
        if (overlay.ClickThrough is not null) buttons.Add(UiPaths.TapThroughButton);
        else
            foreach (var b in PopupButtons(overlay.Go)) buttons.Add(LabelOf(b));
        return new PopupView(overlay.Title, string.Join("\n", texts), buttons);
    }

    internal static string LabelOf(Button b)
    {
        var t = b.GetComponentInChildren<TMP_Text>(false);
        var s = TextOf(t);
        return s.Length > 0 ? s : NameLabel(b);
    }

    /// <summary>
    /// A button's object name without a trailing "Button" ("ContinueButton" → "Continue"): what a popup
    /// shows before its text is filled in, the frame it appears (live, 58.2).
    /// </summary>
    internal static string NameLabel(Button b)
    {
        var n = b.gameObject.name ?? "";
        if (n.EndsWith("Button", StringComparison.Ordinal) && n.Length > 6) return n.Substring(0, n.Length - 6);
        if (n.EndsWith("Btn", StringComparison.Ordinal) && n.Length > 3) return n.Substring(0, n.Length - 3);
        return n;
    }

    internal static string TextOf(TMP_Text? t)
    {
        if (t == null) return "";
        try
        {
            if (!t.gameObject.activeInHierarchy) return "";
            return (t.text ?? "").Trim();
        }
        catch (Exception)
        {
            return "";
        }
    }
}
