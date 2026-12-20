using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BTD_Mod_Helper.Extensions;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Helpers;
using Il2CppAssets.Scripts;
using Il2CppAssets.Scripts.Models.Profile;
using Il2CppAssets.Scripts.Unity.Menu;
using Il2CppAssets.Scripts.Unity.Scenes;
using Il2CppAssets.Scripts.Unity.UI_New;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using Il2CppAssets.Scripts.Unity.UI_New.LevelUp;
using Il2CppAssets.Scripts.Unity.UI_New.Main.HeroSelect;
using Il2CppAssets.Scripts.Unity.UI_New.Popups;
using MelonLoader;
using UnityEngine;
using UnityEngine.UI;

namespace Btd6Mcp.Game.World;

/// <summary>
/// Menu and Match-flow primitives: OpenMenu, PressButton, LoadMatch, ContinueSave, Restart and
/// QuitToMenu. Everything here is what a menu button does:
/// <list type="bullet">
/// <item>LoadMatch is the start sequence proven live (research 07): HideAllPopups, CloseAllMenus,
/// wait until not transitioning, wait 1 s, <c>InGameData.CreateNewInstance</c>,
/// <c>SetupNormalGame(map, null)</c>, set the selected Map, Difficulty and Mode, then
/// <c>UI.instance.LoadGame(null, null, null, true, false)</c>.</item>
/// <item>Restart is <c>InGame.RunRestart</c>; QuitToMenu runs the <c>ReturnToMainMenu</c> coroutine
/// (the v58.0 <c>GoToMainMenu</c> regression, research §3.4).</item>
/// <item>PressButton invokes a button's own <c>onClick</c>, the game's own handler. Purchases press
/// the game's own buy buttons this way; nothing calls a method that takes a price.</item>
/// </list>
/// A popup is pressed only by an explicit PressButton naming it ("popup:&lt;label&gt;" or its path):
/// the Plan behind <c>dismiss_popup</c>. A level-up page with no Button answers "popup:Continue" with
/// the page's own <c>OnClick()</c>, what a player's click on it runs. LoadMatch and ContinueSave refuse while one is open
/// rather than hide it.
/// <para>The reserved path <see cref="UiPaths.TitleStart"/> ("title:start") is the title screen's
/// START: it calls <c>TitleScreen.OnPlayButtonClicked()</c>, the handler START runs (research 07).
/// It is refused while a popup is open, so the Modded Client popup is never answered by it.</para>
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>PressButton path prefix that names a button of the top popup by its label.</summary>
    public const string PopupButtonPrefix = "popup:";

    private const double TransitionTimeoutSec = 10;
    private const long MenuFrames = 600;

    private static IEnumerable<CapabilitySpec> MenuNeeds()
    {
        var open = new[]
        {
            Need.Of<MenuManager>(nameof(MenuManager.OpenMenu), 4),
            Need.Of<MenuManager>(nameof(MenuManager.GetCurrentMenuName), 0),
        };
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.OpenMenu)), open);
        // One capability per menu Screen: only names a primary source opens are opened (research 07, "Menu names").
        foreach (var screen in UiPaths.MenuForScreen.Keys)
            yield return Spec(CapabilityNames.OpenMenu(screen), SceneName(screen) is { } scene && UiPaths.OpenableScreens.Contains(screen)
                ? Concat(open, scene)
                : new[] { Need.Unmapped($"no primary source opens the {screen} menu by name ({UiPaths.MenuForScreen[screen]}) with OpenMenu; research 07, Menu names") });
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.CloseMenus)),
            Need.Of<MenuManager>(nameof(MenuManager.CloseAllMenus), 0),
            Need.Of<MenuManager>(nameof(MenuManager.ForceCloseMenu), 2),
            Need.Of<MenuManager>(nameof(MenuManager.IsTransitioning)),
            Need.Of<MenuManager>(nameof(MenuManager.GetCurrentMenuName), 0));
        // The shop, skin and defeat button paths in UiPaths are placeholders no primary source pins:
        // degraded, so their Plans answer unsupported instead of pressing guesses.
        foreach (var kind in UiPaths.Shop.Keys)
            yield return Spec(CapabilityNames.Shop(kind),
                Need.Unmapped($"the {kind} shop's item and buy-button paths are not pinned from a primary source or a live run; research 07, Menu names"));
        // Hero tiles through the game's own HeroUpgradeDetails.heroButtons; the select button by its path
        // (its path and labels seen live in 58.2; pressing a tile by HeroId is unverified-live, research 07).
        yield return Spec(CapabilityNames.HeroSelect,
            Need.OfStatic(typeof(UnityEngine.Object), nameof(UnityEngine.Object.FindObjectOfType)),
            Need.Of<HeroUpgradeDetails>(nameof(HeroUpgradeDetails.heroButtons)),
            Need.Of<HeroButton>(nameof(HeroButton.HeroId)),
            Need.Of<HeroButton>(nameof(HeroButton.OnClick), 0),
            Need.Of<Il2CppAssets.Scripts.Unity.Player.Btd6Player>(nameof(Il2CppAssets.Scripts.Unity.Player.Btd6Player.HasUnlockedHero), 2),
            Need.Of<Button>(nameof(Button.onClick)),
            Need.Of<Button>(nameof(Button.IsInteractable), 0),
            Need.Of<GameObject>(nameof(GameObject.Find), 1));
        // The Profile level-up pages with no Button, answered by their own click handlers (interop of 58.2;
        // which handler the game's click runs is unverified-live, research 07).
        yield return Spec(CapabilityNames.LevelUpPages,
            Need.Of<GameObject>(nameof(GameObject.Find), 1),
            Need.Of<LevelUpKnowledgeScreen>(nameof(LevelUpKnowledgeScreen.OnClick), 0),
            Need.Of<LevelUpMonkeyMoneyScreen>(nameof(LevelUpMonkeyMoneyScreen.OnClick), 0));
        yield return Spec(CapabilityNames.HeroSkin,
            Need.Unmapped("the hero select Screen's skin buttons are not pinned from a primary source or a live run; research 07, Menu names"));
        yield return Spec(CapabilityNames.DefeatContinue,
            Need.Unmapped("the defeat Screen's continue button path is not pinned from a primary source or a live run; research 07, Menu names"));
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.PressButton)),
            Need.Of<Button>(nameof(Button.onClick)),
            Need.Of<TitleScreen>(nameof(TitleScreen.OnPlayButtonClicked), 0),
            Need.OfStatic(typeof(UnityEngine.Object), nameof(UnityEngine.Object.FindObjectOfType)),
            Need.Of<GameObject>(nameof(GameObject.Find), 1));
        var start = new[]
        {
            Need.Of<PopupScreen>(nameof(PopupScreen.HideAllPopups), 0),
            Need.Of<PopupScreen>(nameof(PopupScreen.IsPopupActive), 0),
            Need.Of<MenuManager>(nameof(MenuManager.CloseAllMenus), 0),
            Need.Of<MenuManager>(nameof(MenuManager.IsTransitioning)),
            Need.Of<InGameData>(nameof(InGameData.CreateNewInstance), 0),
            Need.Of<InGameData>(nameof(InGameData.Editable)),
            Need.Of<InGameData>(nameof(InGameData.SetupNormalGame), 2),
            Need.Of<InGameData>(nameof(InGameData.selectedMap)),
            Need.Of<InGameData>(nameof(InGameData.selectedDifficulty)),
            Need.Of<InGameData>(nameof(InGameData.selectedMode)),
            Need.Of<UI>(nameof(UI.LoadGame), 5),
        };
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.LoadMatch)), start);
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.ContinueSave)), Concat(start,
            Need.Of<ProfileModel>(nameof(ProfileModel.GetSavedMap), 2)));
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.Restart)),
            Need.Of<InGame>(nameof(InGame.RunRestart), 0));
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.QuitToMenu)),
            Need.Of<InGame>(nameof(InGame.ReturnToMainMenu), 0));
    }

    /// <summary>
    /// The one Screen to <c>SceneNames</c> table: for each menu Screen, the game's own constant for
    /// its menu name (the member, a probe need that breaks the build when the game renames it) and
    /// that constant's value, read live. Its keys are <see cref="UiPaths.MenuForScreen"/>'s; Core
    /// cannot see <c>SceneNames</c>, so UiPaths keeps the literal names and OpenMenu checks the two agree.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, (string Member, Func<string> Live)> MenuScenes =
        new Dictionary<string, (string, Func<string>)>
        {
            [ScreenIds.MainMenu] = (nameof(SceneNames.MainMenuUi), () => SceneNames.MainMenuUi),
            [ScreenIds.MapSelect] = (nameof(SceneNames.MapSelectUI), () => SceneNames.MapSelectUI),
            [ScreenIds.DifficultySelect] = (nameof(SceneNames.DifficultySelectUI), () => SceneNames.DifficultySelectUI),
            [ScreenIds.ModeSelect] = (nameof(SceneNames.ModeSelectUI), () => SceneNames.ModeSelectUI),
            [ScreenIds.HeroSelect] = (nameof(SceneNames.HeroDetailsUI), () => SceneNames.HeroDetailsUI),
            [ScreenIds.MonkeyKnowledge] = (nameof(SceneNames.KnowledgeMainUI), () => SceneNames.KnowledgeMainUI),
            [ScreenIds.Store] = (nameof(SceneNames.StoreUI), () => SceneNames.StoreUI),
            [ScreenIds.OtherMenu] = (nameof(SceneNames.TowerUpgradesUI), () => SceneNames.TowerUpgradesUI),
        };

    /// <summary>The probe need on a menu Screen's <c>SceneNames</c> constant; null for a Screen without one.</summary>
    private static Need? SceneName(string screen) =>
        MenuScenes.TryGetValue(screen, out var scene) ? Need.OfStatic(typeof(SceneNames), scene.Member) : null;

    /// <summary>The value of the game's <c>SceneNames</c> constant for an openable Screen, read live; null otherwise.</summary>
    private static string? SceneNameValue(string screen) =>
        UiPaths.OpenableScreens.Contains(screen) && MenuScenes.TryGetValue(screen, out var scene) ? scene.Live() : null;

    // ---------------------------------------------------------------- OpenMenu, PressButton

    private Receipt OpenMenu(Primitive.OpenMenu p)
    {
        var menus = MenuManager.instance;
        if (menus == null) return _receipts.Rejected(Frame, RejectionReasons.NotReady, "the menus are not loaded");
        if (menus.IsTransitioning) return _receipts.Rejected(Frame, RejectionReasons.NotReady, "a menu transition is running");
        var name = p.Name;
        // Never open a name the game may not know: an unknown name leaves MenuManager transitioning
        // for ever (live, 58.2, "StoreMenu"). Actuate already refused Screens whose capability is degraded.
        var screen = UiPaths.ScreenOfMenuName(name);
        if (screen == null || SceneNameValue(screen) is not { } live || live != name)
            return _receipts.Rejected(Frame, RejectionReasons.UiChanged,
                $"menu {name} is not a pinned menu name (the game's SceneNames say {(screen == null ? "nothing" : SceneNameValue(screen) ?? "nothing")})");
        var receipt = _receipts.Open(Frame, (pending, frames) =>
        {
            var m = MenuManager.instance;
            if (m != null && !m.IsTransitioning && m.GetCurrentMenuName() == name)
                return pending with { Status = ReceiptStatus.Accepted };
            return frames > MenuFrames
                ? pending with { Status = ReceiptStatus.Rejected, Reason = RejectionReasons.UiChanged, Raw = "menu " + name + " did not open" }
                : null;
        });
        menus.OpenMenu(p.Name, null, false, true);
        return receipt;
    }

    /// <summary>
    /// Back to the main menu through the game's own navigation: a menu stuck opening is force-closed
    /// (<c>ForceCloseMenu</c>), then <c>CloseAllMenus</c>, the knowledge-dumper's way back (research 07,
    /// "Menu names"). Settles when the main menu is current and nothing is transitioning.
    /// Unverified-live: the stuck case has not been replayed against the game.
    /// </summary>
    private Receipt CloseMenus()
    {
        var menus = MenuManager.instance;
        if (menus == null) return _receipts.Rejected(Frame, RejectionReasons.NotReady, "the menus are not loaded");
        if (InGame.instance != null) return _receipts.Rejected(Frame, RejectionReasons.Other, "a Match is loaded; quit it instead");
        var current = menus.GetCurrentMenuName();
        if (menus.IsTransitioning && !string.IsNullOrEmpty(current) && current != UiPaths.MainMenu)
        {
            _log("closing the menus: " + current + " is stuck opening; force-closing it");
            menus.ForceCloseMenu(current, true);
        }
        var receipt = _receipts.Open(Frame, (pending, frames) =>
        {
            var m = MenuManager.instance;
            if (m != null && !m.IsTransitioning && m.GetCurrentMenuName() == UiPaths.MainMenu)
                return pending with { Status = ReceiptStatus.Accepted };
            return frames > MenuFrames
                ? pending with { Status = ReceiptStatus.Rejected, Reason = RejectionReasons.UiChanged, Raw = "the menus did not return to the main menu" }
                : null;
        });
        menus.CloseAllMenus();
        return receipt;
    }

    private Receipt PressButton(Primitive.PressButton p)
    {
        var path = p.UiPath ?? "";
        if (path == UiPaths.TitleStart) return PressTitleStart();
        if (path.StartsWith(UiPaths.HeroTilePrefix, StringComparison.Ordinal))
            return PressHeroTile(path.Substring(UiPaths.HeroTilePrefix.Length));
        Button? button = null;
        if (path.StartsWith(PopupButtonPrefix, StringComparison.Ordinal))
        {
            var label = GameAccess.Fold(path.Substring(PopupButtonPrefix.Length));
            // A level-up page with no Button: its own click handler, as a player's click anywhere runs it.
            if (TopPopupScreenObject() == null && OverlayNow() is { ClickThrough: { } click } page)
            {
                if (label != GameAccess.Fold(UiPaths.TapThroughButton))
                    return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "\"" + page.Title + "\" has no button " + path.Substring(PopupButtonPrefix.Length));
                click();
                return _receipts.Accepted(Frame);
            }
            var popup = TopPopupObject();
            if (popup == null) return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "no popup is open");
            foreach (var b in PopupButtons(popup))
                if (GameAccess.Fold(LabelOf(b)) == label || GameAccess.Fold(NameLabel(b)) == label)
                {
                    button = b;
                    break;
                }
            if (button == null) return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "the popup has no button " + path.Substring(PopupButtonPrefix.Length));
        }
        else
        {
            var go = GameObject.Find(path);
            if (go == null || !go.activeInHierarchy) return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "no active object at " + path);
            button = go.GetComponent<Button>();
            if (button == null) return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "no Button at " + path);
        }

        if (!button.IsInteractable()) return _receipts.Rejected(Frame, RejectionReasons.NotReady, "the button is not interactable");
        button.onClick.Invoke();
        return _receipts.Accepted(Frame);
    }

    /// <summary>
    /// A Hero's tile on the hero select Screen. Every tile shares one GameObject path (live, 58.2), so
    /// the tile is found through the game's own <c>HeroUpgradeDetails.heroButtons</c> by
    /// <c>HeroButton.HeroId</c>, and the Button on the tile itself runs its <c>onClick</c>, as a
    /// player's click does (<c>HeroButton.OnClick()</c> when the tile has none; a child Button could be
    /// another control, so none is pressed). The game then shows that Hero's details. A Hero the Profile
    /// has not unlocked is refused as locked, by the same <c>HasUnlockedHero</c> the tower_types lens
    /// reads, as FakeWorld does; what the game does when a locked tile is pressed is unverified-live.
    /// </summary>
    private Receipt PressHeroTile(string heroId)
    {
        var player = Player();
        if (player != null && !player.HasUnlockedHero(heroId, false))
            return _receipts.Rejected(Frame, RejectionReasons.Locked, heroId + " is not unlocked");
        var details = UnityEngine.Object.FindObjectOfType<HeroUpgradeDetails>();
        if (details == null || !details.gameObject.activeInHierarchy)
            return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "the hero select Screen is not open");
        var tiles = details.heroButtons;
        if (tiles == null) return _receipts.Rejected(Frame, RejectionReasons.NotReady, "the hero tiles are not built yet");
        foreach (var tile in tiles.ToList())
        {
            if (tile == null || tile.HeroId != heroId) continue;
            if (!tile.gameObject.activeInHierarchy)
                return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "the tile of " + heroId + " is not shown");
            var button = tile.GetComponent<Button>();
            if (button == null)
            {
                tile.OnClick();
                return _receipts.Accepted(Frame);
            }
            if (!button.IsInteractable()) return _receipts.Rejected(Frame, RejectionReasons.NotReady, "the tile of " + heroId + " is not interactable");
            button.onClick.Invoke();
            return _receipts.Accepted(Frame);
        }
        return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "the hero select Screen has no tile for " + heroId);
    }

    /// <summary>START on the title screen: the game's own handler, as a player's click runs it.</summary>
    private Receipt PressTitleStart()
    {
        var title = TitleScreenObject();
        if (title == null) return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "the title screen is not open");
        var popups = PopupScreen.instance;
        if (TopPopupObject() != null || (popups != null && popups.IsPopupActive()))
            return _receipts.Rejected(Frame, RejectionReasons.Other, "a popup is open; it is never dismissed implicitly");
        title.OnPlayButtonClicked();
        return _receipts.Accepted(Frame);
    }

    // ---------------------------------------------------------------- LoadMatch, ContinueSave

    private Receipt LoadMatch(Primitive.LoadMatch p)
    {
        var refusal = StartRefusal();
        if (refusal != null) return refusal;
        var receipt = _receipts.Open(Frame);
        MelonCoroutines.Start(StartMatchRoutine(receipt.Id, p.Map, p.Difficulty, p.Mode, save: null));
        return receipt;
    }

    private Receipt ContinueSave(Primitive.ContinueSave p)
    {
        var refusal = StartRefusal();
        if (refusal != null) return refusal;
        var profile = GameAccess.Profile;
        if (profile == null) return _receipts.Rejected(Frame, RejectionReasons.NotReady, "the Profile is not loaded");
        if (!profile.GetSavedMap(p.Map, out var save) || save == null)
            return _receipts.Rejected(Frame, RejectionReasons.NoneOwned, "no saved Match on " + p.Map);
        var receipt = _receipts.Open(Frame);
        MelonCoroutines.Start(StartMatchRoutine(receipt.Id, save.mapName ?? p.Map, save.mapDifficulty, save.modeName, save));
        return receipt;
    }

    /// <summary>Why a Match cannot be started from here now; null when it can.</summary>
    private Receipt? StartRefusal()
    {
        if (InGame.instance != null) return _receipts.Rejected(Frame, RejectionReasons.Other, "a Match is loaded; quit it first");
        var menus = MenuManager.instance;
        if (menus == null || UI.instance == null) return _receipts.Rejected(Frame, RejectionReasons.NotReady, "the menus are not loaded");
        var popups = PopupScreen.instance;
        if (popups != null && popups.IsPopupActive())
            return _receipts.Rejected(Frame, RejectionReasons.Other, "a popup is open; it is never dismissed implicitly");
        return null;
    }

    private IEnumerator StartMatchRoutine(string receiptId, string map, string difficulty, string mode, MapSaveDataModel? save)
    {
        PopupScreen.instance?.HideAllPopups();
        MenuManager.instance.CloseAllMenus();

        var until = Time.realtimeSinceStartupAsDouble + TransitionTimeoutSec;
        while (MenuManager.instance != null && MenuManager.instance.IsTransitioning && Time.realtimeSinceStartupAsDouble < until)
            yield return null;
        if (MenuManager.instance == null || MenuManager.instance.IsTransitioning)
        {
            _receipts.Reject(receiptId, RejectionReasons.NotReady, "menus did not settle");
            yield break;
        }
        yield return new WaitForSecondsRealtime(1f);

        try
        {
            InGameData.CreateNewInstance();
            var data = InGameData.Editable;
            data.SetupNormalGame(map, null);
            data.selectedMap = map;
            data.selectedDifficulty = difficulty;
            data.selectedMode = mode;
            UI.instance.LoadGame(null, null, save, true, false);
            _receipts.Accept(receiptId);
        }
        catch (Exception e)
        {
            _receipts.Reject(receiptId, RejectionReasons.Other, e.GetType().Name + ": " + e.Message);
        }
    }

    // ---------------------------------------------------------------- Restart, QuitToMenu

    private Receipt Restart()
    {
        var inGame = GameAccess.RequireInGame();
        inGame.RunRestart();
        return _receipts.Accepted(Frame);
    }

    private Receipt QuitToMenu()
    {
        var inGame = GameAccess.RequireInGame();
        inGame.ReturnToMainMenu().StartCoroutine();
        return _receipts.Accepted(Frame);
    }
}
