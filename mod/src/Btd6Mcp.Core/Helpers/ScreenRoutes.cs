using System.Collections.Generic;
using System.Linq;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Plans;

namespace Btd6Mcp.Core.Helpers;

/// <summary>One hop between menu Screens: open this menu, then expect that Screen.</summary>
public sealed record MenuStep(string Menu, string Expect);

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
/// Claude must choose (design §2.5).
/// </summary>
public static class ScreenRoutes
{
    public static readonly IReadOnlyList<string> MenuScreens = new[]
    {
        ScreenIds.MainMenu, ScreenIds.MapSelect, ScreenIds.DifficultySelect, ScreenIds.ModeSelect,
        ScreenIds.HeroSelect, ScreenIds.MonkeyKnowledge, ScreenIds.Store, ScreenIds.OtherMenu,
    };

    public static readonly IReadOnlyList<string> MatchScreens = new[] { ScreenIds.InMatch, ScreenIds.Victory, ScreenIds.Defeat };

    public static Route Plan(string from, string to)
    {
        if (MatchScreens.Contains(from)) return new Route.Unreachable("quit");
        if (!MenuScreens.Contains(from)) return new Route.Unreachable(null); // title, loading
        if (from == to) return new Route.Steps(new MenuStep[0]);
        if (!UiPaths.MenuForScreen.TryGetValue(to, out var menu)) return new Route.Unreachable(null);
        // MenuManager opens any menu from any menu, so every route is one hop (placeholder, live conformance pins it).
        return new Route.Steps(new[] { new MenuStep(menu, to) });
    }

    /// <summary>
    /// The Plan to suggest in a wrong_screen error. Plan names, not tool names: only the TS side
    /// knows tool names (design §1.2, NextStep).
    /// </summary>
    public static string? SuggestFor(PlanSpec spec, string actual)
    {
        var wantsMatch = spec.RequiredScreens is { } req && req.Contains(ScreenIds.InMatch);
        var wantsMenu = spec.RequiredScreens is { } r2 && r2.Contains(ScreenIds.MainMenu);
        if (wantsMenu && MatchScreens.Contains(actual)) return "quit";
        if (wantsMatch && MenuScreens.Contains(actual)) return "start_match";
        if (wantsMatch && actual == ScreenIds.Victory) return "freeplay";
        if (wantsMatch && actual == ScreenIds.Defeat) return "defeat_continue";
        return null;
    }
}
