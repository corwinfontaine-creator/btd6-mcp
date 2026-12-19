using System.Collections.Generic;
using System.Linq;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Plans;

namespace Btd6Mcp.Core.Helpers;

/// <summary>
/// One hop between Screens: open <paramref name="Menu"/> (or, when <paramref name="Press"/> is set,
/// press that button instead), then expect <paramref name="Expect"/>.
/// </summary>
public sealed record MenuStep(string? Menu, string Expect, string? Press = null)
{
    /// <summary>A hop made by pressing a button, as the title screen's START.</summary>
    public static MenuStep Pressing(string path, string expect) => new(null, expect, path);
}

public abstract record Route
{
    private Route() { }

    public sealed record Steps(IReadOnlyList<MenuStep> Hops) : Route;

    /// <summary><paramref name="Hint"/>: the Plan to call first, when there is one.</summary>
    public sealed record Unreachable(string? Hint) : Route;
}

/// <summary>
/// The small graph of menu Screens. Leaving a Match is never planned implicitly: from in_match,
/// victory or defeat the answer is Unreachable with hint "quit", because leaving is an Action
/// Claude must choose (design §2.5). The title screen is left the way a player leaves it, by
/// pressing START (<see cref="UiPaths.TitleStart"/>), which lands on the main menu.
/// </summary>
public static class ScreenRoutes
{
    public static readonly IReadOnlyList<string> MenuScreens = new[]
    {
        ScreenIds.MainMenu, ScreenIds.MapSelect, ScreenIds.DifficultySelect, ScreenIds.ModeSelect,
        ScreenIds.HeroSelect, ScreenIds.MonkeyKnowledge, ScreenIds.Store, ScreenIds.OtherMenu,
    };

    public static readonly IReadOnlyList<string> MatchScreens = new[] { ScreenIds.InMatch, ScreenIds.Victory, ScreenIds.Defeat };

    /// <summary>Where a menu Plan may start: any menu Screen, or the title screen it routes out of.</summary>
    public static readonly IReadOnlyList<string> MenuPlanScreens = new[] { ScreenIds.Title }.Concat(MenuScreens).ToArray();

    public static Route Plan(string from, string to)
    {
        if (MatchScreens.Contains(from)) return new Route.Unreachable("quit");
        if (from == ScreenIds.Title) return FromTitle(to);
        if (!MenuScreens.Contains(from)) return new Route.Unreachable(null); // loading
        if (from == to) return new Route.Steps(new MenuStep[0]);
        if (!UiPaths.MenuForScreen.TryGetValue(to, out var menu)) return new Route.Unreachable(null);
        // MenuManager opens any menu from any menu, so every route is one hop (placeholder, live conformance pins it).
        return new Route.Steps(new[] { new MenuStep(menu, to) });
    }

    private static Route FromTitle(string to)
    {
        if (to == ScreenIds.Title) return new Route.Steps(new MenuStep[0]);
        var start = MenuStep.Pressing(UiPaths.TitleStart, ScreenIds.MainMenu);
        if (Plan(ScreenIds.MainMenu, to) is not Route.Steps rest) return new Route.Unreachable(null);
        return new Route.Steps(new[] { start }.Concat(rest.Hops).ToArray());
    }

    /// <summary>
    /// The Plan to suggest in a wrong_screen error. Plan names, not tool names: only the TS side
    /// knows tool names (design §1.2, NextStep).
    /// </summary>
    public static string? SuggestFor(PlanSpec spec, string actual) => SuggestFor(spec.RequiredScreens, actual);

    /// <summary>The Plan to suggest when something that needs <paramref name="required"/> was asked on <paramref name="actual"/>.</summary>
    public static string? SuggestFor(IReadOnlyList<string>? required, string actual)
    {
        var wantsMatch = required is { } req && req.Contains(ScreenIds.InMatch);
        var wantsMenu = required is { } r2 && r2.Contains(ScreenIds.MainMenu);
        if (wantsMenu && MatchScreens.Contains(actual)) return "quit";
        if (wantsMatch && MenuPlanScreens.Contains(actual)) return "start_match";
        if (wantsMatch && actual == ScreenIds.Victory) return "freeplay";
        if (wantsMatch && actual == ScreenIds.Defeat) return "defeat_continue";
        return null;
    }
}
