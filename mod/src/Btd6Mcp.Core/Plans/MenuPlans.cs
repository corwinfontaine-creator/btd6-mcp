using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Events;
using Btd6Mcp.Core.Helpers;
using static Btd6Mcp.Core.Plans.PlanCatalog;

namespace Btd6Mcp.Core.Plans;

/// <summary>Menus and Match flow (design §3.3), except the Purchases.</summary>
internal static class MenuPlans
{
    private static readonly IReadOnlyList<string> MatchScreens = ScreenRoutes.MatchScreens;
    private static readonly string[] OnSave = { "refuse", "overwrite" };

    public static IEnumerable<PlanSpec> All() => new[]
    {
        StartMatch(), ContinueSave(), ChooseHero(), Restart(), Quit(), Freeplay(), PressPopup(),
    };

    // ---------------- helpers shared with PurchasePlans ----------------

    /// <summary>Waits until the Screen is <paramref name="target"/> and settled (<see cref="Settle"/>).</summary>
    internal static IEnumerable<Step> WaitSettledOn(PlanContext ctx, string target, Ref<Observation> into)
    {
        var settle = new Settle();
        while (true)
        {
            var obs = ctx.Observe(Lenses.Screen, Lenses.Match, Lenses.Board);
            if (settle.Count(Settle.StillOn(obs.Screen, target))) { into.Value = obs; yield break; }
            yield return Step.NextFrame;
        }
    }

    /// <summary>How long an opening menu may take to settle before the Plan closes the menus again.</summary>
    internal const double MenuSettleSec = 5;

    /// <summary>How long closing the menus back to the main menu may take.</summary>
    internal const double MenuRecoverSec = 10;

    /// <summary>
    /// Waits until <paramref name="first"/>'s primitive has landed: the Screen is <paramref name="target"/>,
    /// settled (<see cref="Settle"/>), and <paramref name="arrived"/> holds (a new Match, for restart). The
    /// Screen decides, not the receipt: a load answers after hundreds of frames (live, 58.2) and the
    /// game may be there before its receipt settles. Only a rejected receipt or a popup (an
    /// account-decision one included, as unexpected_popup) ends the wait early; otherwise the Plan's
    /// own deadline does. Reports progress <c>{stage: "loading"}</c> meanwhile.
    /// </summary>
    internal static IEnumerable<Step> WaitArrival(PlanContext ctx, Receipt first, string target, Ref<Observation> into,
        Func<Receipt, PlanFailedException> rejected, Func<Observation, bool>? arrived = null)
    {
        yield return new Step.Progress(new JsonObject { ["stage"] = "loading" });
        var receipt = first;
        var settle = new Settle();
        while (true)
        {
            if (receipt.Status == ReceiptStatus.Rejected) throw rejected(receipt);
            var pending = receipt.Status == ReceiptStatus.Pending ? new[] { first.Id } : null;
            var obs = ctx.Observe(new LensSet(new[] { Lenses.Screen, Lenses.Match, Lenses.Board }, Receipts: pending));
            if (obs.Receipts is not null && obs.Receipts.TryGetValue(first.Id, out var now)) receipt = now;
            if (receipt.Status == ReceiptStatus.Rejected) throw rejected(receipt);
            if (settle.Count(Settle.StillOn(obs.Screen, target) && (arrived?.Invoke(obs) ?? true))) { into.Value = obs; yield break; }
            yield return Step.NextFrame;
        }
    }

    /// <summary>Routes between menu Screens with ScreenRoutes, out of the title screen too; never out of a Match.</summary>
    internal static IEnumerable<Step> RouteTo(PlanContext ctx, string target)
    {
        var from = ctx.Observe(Lenses.Screen).Screen.Id;
        var route = ScreenRoutes.Plan(from, target);
        if (route is Route.Unreachable u)
            throw Errors.WrongScreen(new[] { target }, from, u.Hint);
        var hops = ((Route.Steps)route).Hops;
        foreach (var hop in hops)
            if (hop.Menu is not null) ctx.Require(CapabilityNames.OpenMenu(hop.Expect));
        foreach (var hop in hops)
        {
            var obs = new Ref<Observation>();
            if (hop.Press is { } path)
            {
                // START on the title screen: the game loads the Profile and the menus (seconds).
                var pressed = ctx.Actuate(new Primitive.PressButton(path));
                foreach (var s in WaitArrival(ctx, pressed, hop.Expect, obs, r => PressRejected(path, r))) yield return s;
                continue;
            }
            foreach (var s in OpenMenu(ctx, hop.Menu!, hop.Expect)) yield return s;
        }
    }

    /// <summary>
    /// Opens one menu and waits for it to settle on <paramref name="expect"/>. A menu that has not
    /// settled within <see cref="MenuSettleSec"/> is undone through the game's own navigation
    /// (<see cref="Primitive.CloseMenus"/>, back to the main menu), and the Plan fails
    /// rejected_by_game (ui_changed): an opening that never finishes leaves the game transitioning for
    /// ever and refuses every later Plan as not_settled (live, 58.2).
    /// </summary>
    private static IEnumerable<Step> OpenMenu(PlanContext ctx, string menu, string expect)
    {
        var first = ctx.Actuate(new Primitive.OpenMenu(menu));
        if (first.Status == ReceiptStatus.Rejected)
            throw Errors.Rejected(RejectionReasons.UiChanged, $"The game did not open {menu}.",
                new JsonObject { ["menu"] = menu, ["raw"] = first.Raw });
        var until = ctx.Host.Now + MenuSettleSec;
        var receipt = first;
        var settle = new Settle();
        while (true)
        {
            var obs = ctx.Observe(new LensSet(new[] { Lenses.Screen }, Receipts: new[] { first.Id }));
            if (obs.Receipts is not null && obs.Receipts.TryGetValue(first.Id, out var now)) receipt = now;
            if (settle.Count(Settle.StillOn(obs.Screen, expect))) yield break;
            if (receipt.Status == ReceiptStatus.Rejected || ctx.Host.Now > until) break;
            yield return Step.NextFrame;
        }

        var recovered = new Ref<bool>();
        foreach (var s in CloseMenus(ctx, recovered)) yield return s;
        throw Errors.Rejected(RejectionReasons.UiChanged,
            recovered.Value
                ? $"The game did not settle on {menu} within {MenuSettleSec:0} s, so its menus were closed back to the main menu. Nothing was bought or changed."
                : $"The game did not settle on {menu} within {MenuSettleSec:0} s, and closing its menus did not reach the main menu either; the game may need a restart.",
            new JsonObject { ["menu"] = menu, ["recovered"] = recovered.Value, ["raw"] = receipt.Raw });
    }

    /// <summary>Closes the menus back to a settled main menu, up to <see cref="MenuRecoverSec"/>. Sets whether it got there.</summary>
    private static IEnumerable<Step> CloseMenus(PlanContext ctx, Ref<bool> recovered)
    {
        var first = ctx.Actuate(new Primitive.CloseMenus());
        if (first.Status == ReceiptStatus.Rejected) yield break;
        var until = ctx.Host.Now + MenuRecoverSec;
        var receipt = first;
        var settle = new Settle();
        while (ctx.Host.Now <= until && receipt.Status != ReceiptStatus.Rejected)
        {
            yield return Step.NextFrame;
            var obs = ctx.Observe(new LensSet(new[] { Lenses.Screen }, Receipts: new[] { first.Id }));
            if (obs.Receipts is not null && obs.Receipts.TryGetValue(first.Id, out var now)) receipt = now;
            if (settle.Count(Settle.StillOn(obs.Screen, ScreenIds.MainMenu))) { recovered.Value = true; yield break; }
        }
    }

    private static PlanFailedException PressRejected(string path, Receipt r) =>
        Errors.Rejected(r.Reason ?? RejectionReasons.UiChanged, $"The game did not press {path}.",
            new JsonObject { ["path"] = path, ["raw"] = r.Raw });

    /// <summary>Leaves the title screen for the main menu when the game is on it; otherwise nothing.</summary>
    internal static IEnumerable<Step> LeaveTitle(PlanContext ctx) =>
        ctx.Observe(Lenses.Screen).Screen.Id == ScreenIds.Title ? RouteTo(ctx, ScreenIds.MainMenu) : Enumerable.Empty<Step>();

    internal static IEnumerable<Step> Press(PlanContext ctx, string path)
    {
        var receipt = new Ref<Receipt>();
        foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.PressButton(path)), receipt)) yield return s;
        if (receipt.Value!.Status == ReceiptStatus.Rejected) throw PressRejected(path, receipt.Value);
    }

    /// <summary>
    /// Presses a popup button, retrying for up to <see cref="PopupOpeningFrames"/> while the game answers
    /// not_ready: a popup's buttons are not interactable while it animates in (live, 58.2).
    /// </summary>
    internal static IEnumerable<Step> PressPopupButton(PlanContext ctx, string path)
    {
        for (var frame = 0; ; frame++)
        {
            var receipt = new Ref<Receipt>();
            foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.PressButton(path)), receipt)) yield return s;
            var r = receipt.Value!;
            if (r.Status != ReceiptStatus.Rejected) yield break;
            if (r.Reason != RejectionReasons.NotReady || frame >= PopupOpeningFrames) throw PressRejected(path, r);
            yield return Step.NextFrame;
        }
    }

    /// <summary>About 5 s: longer than any popup's closing animation (live, 58.2: the CHIMPS rules popup took over 1 s).</summary>
    internal const int PopupClosingFrames = 300;

    /// <summary>About 3 s at 60 frames a second: longer than any popup's opening animation.</summary>
    internal const int PopupOpeningFrames = 180;

    // ---------------- start_match ----------------

    private static PlanSpec StartMatch() => new("start_match", PlanKind.Action, ScreenRoutes.MenuPlanScreens,
        new[] { "lens.names", "prim.LoadMatch" }, 60,
        Ex(("map", "Monkey Meadow"), ("difficulty", "Hard"), ("mode", "CHIMPS")),
        r =>
        {
            var map = r.String("map", required: true);
            var difficulty = r.String("difficulty", required: true);
            var mode = r.String("mode") ?? "Standard";
            var hero = r.String("hero");
            var onSave = r.OneOf("onSave", OnSave, fallback: "refuse")!;
            return ctx => StartMatchRun(ctx, map!, difficulty!, mode, hero, onSave);
        });

    private static IEnumerable<Step> StartMatchRun(PlanContext ctx, string mapIn, string diffIn, string modeIn, string? hero, string onSave)
    {
        foreach (var s in LeaveTitle(ctx)) yield return s;
        var map = ctx.ResolveName("map", mapIn);
        var difficulty = ctx.ResolveName("difficulty", diffIn);
        var mode = ctx.ResolveName("mode", modeIn);
        if (hero is not null)
            foreach (var s in ChooseHeroRun(ctx, hero, null, done: false)) yield return s;

        var save = SaveOn(ctx, map);
        if (save is not null && onSave == "refuse")
            throw new PlanFailedException(ErrorCodes.SaveExists,
                $"{map} has a saved Match ({save.Display}). Continue it with continue_save, or start over with onSave: \"overwrite\".",
                new JsonObject { ["map"] = map, ["round"] = RoundOf(save) });

        var obs = new Ref<Observation>();
        foreach (var s in WaitArrival(ctx, ctx.Actuate(new Primitive.LoadMatch(map, difficulty, mode)), ScreenIds.InMatch, obs,
                     r => Errors.Rejected(r.Reason ?? RejectionReasons.Other, $"The game did not start {map} {difficulty} {mode}.",
                         new JsonObject { ["raw"] = r.Raw })))
            yield return s;
        yield return new Step.Done(new JsonObject
        {
            ["started"] = true, ["map"] = map, ["difficulty"] = difficulty, ["mode"] = mode, ["matchId"] = obs.Value!.Match?.Id,
        });
    }

    /// <summary>The saved Match on a Map, from the live <c>names(save)</c> lens: id = Map, display = "round N".</summary>
    private static NameEntry? SaveOn(PlanContext ctx, string map) =>
        ctx.Observe(new LensSet(new[] { Lenses.Names }, NamesKind: NameKinds.Save)).Names?.Entries.FirstOrDefault(e => e.Id == map);

    private static int? RoundOf(NameEntry save)
    {
        var digits = new string(save.Display.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var n) ? n : null;
    }

    // ---------------- continue_save ----------------

    private static PlanSpec ContinueSave() => new("continue_save", PlanKind.Action, ScreenRoutes.MenuPlanScreens,
        new[] { "lens.names", "prim.ContinueSave" }, 60,
        Ex(("map", "Monkey Meadow")),
        r =>
        {
            var map = r.String("map", required: true);
            return ctx => ContinueSaveRun(ctx, map!);
        });

    private static IEnumerable<Step> ContinueSaveRun(PlanContext ctx, string mapIn)
    {
        foreach (var s in LeaveTitle(ctx)) yield return s;
        var map = ctx.ResolveName("map", mapIn);
        if (SaveOn(ctx, map) is null)
            throw Errors.Rejected(RejectionReasons.Other, $"There is no saved Match on {map}; start one with start_match.");
        var obs = new Ref<Observation>();
        foreach (var s in WaitArrival(ctx, ctx.Actuate(new Primitive.ContinueSave(map)), ScreenIds.InMatch, obs,
                     r => Errors.Rejected(r.Reason ?? RejectionReasons.Other, $"The game did not continue {map}.")))
            yield return s;
        yield return new Step.Done(new JsonObject
        {
            ["continued"] = true, ["map"] = map, ["round"] = obs.Value!.Board?.Round, ["matchId"] = obs.Value.Match?.Id,
        });
    }

    // ---------------- choose_hero ----------------

    private static PlanSpec ChooseHero() => new("choose_hero", PlanKind.Action, ScreenRoutes.MenuPlanScreens,
        new[] { "lens.names", "lens.tower_types", "lens.ui", "prim.OpenMenu", "prim.PressButton" }, 30,
        Ex(("hero", "Quincy")),
        r =>
        {
            var hero = r.String("hero", required: true);
            var skin = r.String("skin");
            return ctx => ChooseHeroRun(ctx, hero!, skin, done: true);
        });

    private static IEnumerable<Step> ChooseHeroRun(PlanContext ctx, string input, string? skin, bool done)
    {
        foreach (var s in LeaveTitle(ctx)) yield return s;
        var hero = ctx.ResolveName("hero", input);
        var name = ctx.Observe(Lenses.TowerTypes).TowerTypes?.FirstOrDefault(t => t.Id == hero)?.Name ?? hero;
        ctx.Require(CapabilityNames.HeroSelect);
        if (skin is not null) ctx.Require(CapabilityNames.HeroSkin);
        foreach (var s in RouteTo(ctx, ScreenIds.HeroSelect)) yield return s;

        // The game world refuses a locked Hero's tile (GameWorld asks the Profile, as the tower_types lens does).
        var tilePath = UiPaths.HeroTile(hero);
        var tile = new Ref<Receipt>();
        foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.PressButton(tilePath)), tile)) yield return s;
        if (tile.Value!.Status == ReceiptStatus.Rejected)
            throw tile.Value.Reason == RejectionReasons.Locked
                ? Errors.Rejected(RejectionReasons.Locked, $"{name} is not unlocked; purchase it first.",
                    new JsonObject { ["path"] = tilePath, ["raw"] = tile.Value.Raw })
                : PressRejected(tilePath, tile.Value);
        if (skin is not null) foreach (var s in Press(ctx, UiPaths.HeroSkinButton(skin))) yield return s;

        // The Profile says which Hero is selected (live, 58.2: the select button goes inactive for the
        // selected Hero, and "Selected" is plain text, so the button cannot prove it). A degraded
        // profile lens, or a degraded Selected Hero read, leaves only the button.
        var profile = ctx.Observe(Lenses.Profile).Profile;
        var profileReadable = profile is not null && ctx.World.Probe().IsOk(CapabilityNames.SelectedHero);
        if (profile?.SelectedHero == hero)
        {
            if (done) yield return new Step.Done(HeroChosen(hero, skin, alreadySelected: true, HeroConfirmedBy.Profile));
            yield break;
        }

        // A Hero that is not the selected one shows the select button, labelled "Select".
        var shown = new Ref<Observation>();
        foreach (var s in ctx.WaitFor(new LensSet(new[] { Lenses.Ui }), o => HeroConfirmLabel(o) is not null, shown,
                     HeroPanelFrames, profileReadable
                         ? $"the Select button for {name}"
                         : $"the Select button for {name}; the Profile's Selected Hero cannot be read, so whether {name} already is the Selected Hero is unknown"))
            yield return s;
        var label = HeroConfirmLabel(shown.Value!)!;
        if (!IsLabel(label, UiPaths.HeroSelectLabel))
            throw Errors.Rejected(RejectionReasons.UiChanged,
                $"The hero select button reads \"{label}\", not \"{UiPaths.HeroSelectLabel}\"; it was not pressed.",
                new JsonObject { ["path"] = UiPaths.HeroConfirm, ["label"] = label });
        foreach (var s in Press(ctx, UiPaths.HeroConfirm)) yield return s;

        // Proof: the Profile's Selected Hero becomes this one. When it cannot be read, the select button
        // going away is the only sign, and a weaker one (it would also go if the panel closed).
        var confirmedBy = profileReadable ? HeroConfirmedBy.Profile : HeroConfirmedBy.SelectButtonGone;
        var selected = new Ref<Observation>();
        foreach (var s in confirmedBy == HeroConfirmedBy.Profile
                     ? ctx.WaitFor(new LensSet(new[] { Lenses.Profile }), o => o.Profile?.SelectedHero == hero, selected,
                         HeroPanelFrames, $"the Profile's Selected Hero to become {name}")
                     : ctx.WaitFor(new LensSet(new[] { Lenses.Ui }), o => HeroConfirmLabel(o) is null, selected,
                         HeroPanelFrames, $"the Select button to go away after selecting {name}"))
            yield return s;
        if (done) yield return new Step.Done(HeroChosen(hero, skin, alreadySelected: false, confirmedBy));
    }

    /// <summary>How <c>choose_hero</c> knew the Hero was selected: <c>result.confirmedBy</c> on the wire.</summary>
    internal static class HeroConfirmedBy
    {
        /// <summary>The Profile's Selected Hero is the Hero (<c>ProfileModel.primaryHero</c>).</summary>
        public const string Profile = "profile";

        /// <summary>The Profile's Selected Hero could not be read; the select button went away after the press. Weaker.</summary>
        public const string SelectButtonGone = "select_button_gone";
    }

    private static JsonObject HeroChosen(string hero, string? skin, bool alreadySelected, string confirmedBy) => new()
    {
        ["hero"] = hero, ["skin"] = skin, ["alreadySelected"] = alreadySelected, ["confirmedBy"] = confirmedBy,
    };

    /// <summary>About 1 s: the hero detail panel rebinds within a frame or two of a tile press.</summary>
    private const int HeroPanelFrames = 60;

    /// <summary>The hero select button's label, or null while it is not on the Screen (or not active).</summary>
    private static string? HeroConfirmLabel(Observation o) =>
        o.Ui?.Buttons.FirstOrDefault(b => b.Path == UiPaths.HeroConfirm)?.Text;

    private static bool IsLabel(string? text, string label) =>
        text is not null && string.Equals(text.Trim(), label, StringComparison.OrdinalIgnoreCase);

    // ---------------- restart / quit / freeplay ----------------

    private static PlanSpec Restart() => new("restart", PlanKind.Action, MatchScreens,
        new[] { "prim.Restart" }, 60, Ex(), _ => RestartRun, survivesMatchChange: true);

    private static IEnumerable<Step> RestartRun(PlanContext ctx)
    {
        var old = ctx.Observe(Lenses.Match).Match?.Id;
        var obs = new Ref<Observation>();
        // The old Match is still on screen, settled, until the restart's load begins: wait for a new one.
        foreach (var s in WaitArrival(ctx, ctx.Actuate(new Primitive.Restart()), ScreenIds.InMatch, obs,
                     r => Errors.Rejected(r.Reason ?? RejectionReasons.Other, "The game did not restart."),
                     o => o.Match?.Id is { } id && id != old))
            yield return s;
        yield return new Step.Done(new JsonObject { ["restarted"] = true, ["previousMatchId"] = old, ["matchId"] = obs.Value!.Match?.Id });
    }

    private static PlanSpec Quit() => new("quit", PlanKind.Action, MatchScreens,
        new[] { "prim.QuitToMenu" }, 30, Ex(), _ => QuitRun, survivesMatchChange: true);

    private static IEnumerable<Step> QuitRun(PlanContext ctx)
    {
        var obs = new Ref<Observation>();
        foreach (var s in WaitArrival(ctx, ctx.Actuate(new Primitive.QuitToMenu()), ScreenIds.MainMenu, obs,
                     r => Errors.Rejected(r.Reason ?? RejectionReasons.Other, "The game did not quit to the menu.")))
            yield return s;
        yield return new Step.Done(new JsonObject { ["quit"] = true });
    }

    private static PlanSpec Freeplay() => new("freeplay", PlanKind.Action, new[] { ScreenIds.Victory },
        new[] { "prim.PressButton" }, 30, Ex(), _ => FreeplayRun);

    private static IEnumerable<Step> FreeplayRun(PlanContext ctx)
    {
        foreach (var s in Press(ctx, UiPaths.FreeplayButton)) yield return s;
        var obs = new Ref<Observation>();
        foreach (var s in WaitSettledOn(ctx, ScreenIds.InMatch, obs)) yield return s;
        yield return new Step.Done(new JsonObject { ["freeplay"] = true, ["round"] = obs.Value!.Board?.Round });
    }

    // ---------------- press_popup ----------------

    private static PlanSpec PressPopup() => new("press_popup", PlanKind.Action, null,
        new[] { "prim.PressButton" }, 10,
        Ex(("button", "OK")),
        r =>
        {
            var button = r.String("button", required: true);
            var userDecision = r.Bool("userDecision") ?? false;
            return ctx => PressPopupRun(ctx, button!, userDecision);
        }, allowsPopup: true);

    /// <summary>
    /// Presses one button of the open popup. A popup that decides something about the player's
    /// account (<see cref="UiPaths.AccountDecisionPopups"/>) is pressed only with
    /// <c>userDecision: true</c>, the caller's word that the user chose that button; without it the
    /// answer is confirmation_required and nothing is pressed. No other Plan presses one.
    /// A page a player clicks through (<see cref="UiPaths.TapThroughPages"/>) needs
    /// <see cref="CapabilityNames.LevelUpPages"/>; a popup with no button at all is refused unpressed.
    /// </summary>
    private static IEnumerable<Step> PressPopupRun(PlanContext ctx, string input, bool userDecision)
    {
        var popup = ctx.Observe(Lenses.Screen).Screen.Popup
                    ?? throw Errors.Rejected(RejectionReasons.Other, "No popup is open.");
        if (UiPaths.IsAccountDecision(popup) && !userDecision)
            throw Errors.AccountDecisionRequired(popup);
        if (popup.Buttons.Count == 0)
            throw Errors.Rejected(RejectionReasons.UiChanged,
                $"\"{popup.Title}\" shows no button the mod can press, and the mod knows no handler for it; nothing was pressed. A player clicks through it in the game.",
                new JsonObject { ["title"] = popup.Title, ["buttons"] = new JsonArray() });
        if (UiPaths.IsTapThrough(popup)) ctx.Require(CapabilityNames.LevelUpPages);
        var label = PlanContext.ResolveIn("popup_button", input, popup.Buttons.Select(b => new NameEntry(b, b)).ToList());
        foreach (var s in PressPopupButton(ctx, UiPaths.PopupButton(label))) yield return s;
        var obs = new Ref<Observation>();
        foreach (var s in ctx.WaitFor(new LensSet(new[] { Lenses.Screen }), o => o.Screen.Popup is not { } now || now.Title != popup.Title || now.Body != popup.Body, obs, PopupClosingFrames, "the popup to close", pressed: label))
            yield return s;
        yield return new Step.Done(new JsonObject { ["pressed"] = label, ["title"] = popup.Title });
    }
}
