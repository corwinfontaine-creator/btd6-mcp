using System;
using System.Collections;
using System.Collections.Generic;
using BTD_Mod_Helper.Extensions;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Helpers;
using Il2CppAssets.Scripts.Models.Profile;
using Il2CppAssets.Scripts.Unity.Menu;
using Il2CppAssets.Scripts.Unity.Scenes;
using Il2CppAssets.Scripts.Unity.UI_New;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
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
/// the Plan behind <c>dismiss_popup</c>. LoadMatch and ContinueSave refuse while one is open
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
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.OpenMenu)),
            Need.Of<MenuManager>(nameof(MenuManager.OpenMenu), 4),
            Need.Of<MenuManager>(nameof(MenuManager.GetCurrentMenuName), 0));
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

    // ---------------------------------------------------------------- OpenMenu, PressButton

    private Receipt OpenMenu(Primitive.OpenMenu p)
    {
        var menus = MenuManager.instance;
        if (menus == null) return _receipts.Rejected(Frame, RejectionReasons.NotReady, "the menus are not loaded");
        if (menus.IsTransitioning) return _receipts.Rejected(Frame, RejectionReasons.NotReady, "a menu transition is running");
        var name = p.Name;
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

    private Receipt PressButton(Primitive.PressButton p)
    {
        var path = p.UiPath ?? "";
        if (path == UiPaths.TitleStart) return PressTitleStart();
        Button? button = null;
        if (path.StartsWith(PopupButtonPrefix, StringComparison.Ordinal))
        {
            var popup = TopPopupObject();
            if (popup == null) return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "no popup is open");
            var label = GameAccess.Fold(path.Substring(PopupButtonPrefix.Length));
            foreach (var b in PopupButtons(popup))
                if (GameAccess.Fold(LabelOf(b)) == label)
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
