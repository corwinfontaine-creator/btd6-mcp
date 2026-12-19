using System.Collections.Generic;

namespace Btd6Mcp.Core.Contract;

/// <summary>
/// The Screen the player is on, read in the same frame as the reply (the <c>screen</c> lens).
/// </summary>
/// <param name="Id">One of <see cref="ScreenIds"/>.</param>
/// <param name="Phase">In a Match: one of <see cref="MatchPhases"/>; otherwise null.</param>
/// <param name="Transitioning">A menu transition is running (MenuManager.IsTransitioning).</param>
/// <param name="Loading">The game is loading, or its singletons are not there yet.</param>
/// <param name="Popup">An open popup. Never auto-dismissed.</param>
/// <param name="Mode">The Mode facts of the current Match; null outside one.</param>
public sealed record ScreenView(
    string Id,
    string? Phase = null,
    bool Transitioning = false,
    bool Loading = false,
    PopupView? Popup = null,
    ModeFacts? Mode = null);

/// <summary>An open popup: its text and its buttons' labels.</summary>
public sealed record PopupView(string Title, string Body, IReadOnlyList<string> Buttons);

/// <summary>The Map, Difficulty and Mode of a Match, and whether it is a Flaggable Mode.</summary>
/// <param name="Flaggable">Mod Helper's <c>CanGetFlagged()</c>. The only input to the ActionGate (ADR 0005).</param>
/// <param name="AccountFlagged"><c>IsAccountFlagged()</c>; null when the Profile is not loaded (it throws on the title screen).</param>
/// <param name="MapName">The Map's display name as the game shows it; null when it cannot be read (TS then spaces <see cref="Map"/>).</param>
/// <param name="EventName">The event's own name in a race, boss, CT, Odyssey or challenge Match (e.g. "Bloon Sprint"); null otherwise or when unknown.</param>
public sealed record ModeFacts(
    string Map,
    string Difficulty,
    string Mode,
    bool Flaggable,
    bool? AccountFlagged = null,
    string? MapName = null,
    string? EventName = null);

/// <summary>Values of <see cref="ScreenView.Id"/>.</summary>
public static class ScreenIds
{
    public const string Title = "title";
    public const string MainMenu = "main_menu";
    public const string MapSelect = "map_select";
    public const string DifficultySelect = "difficulty_select";
    public const string ModeSelect = "mode_select";
    public const string HeroSelect = "hero_select";
    public const string MonkeyKnowledge = "monkey_knowledge";
    public const string Store = "store";
    public const string OtherMenu = "other_menu";
    public const string Loading = "loading";
    public const string InMatch = "in_match";
    public const string Victory = "victory";
    public const string Defeat = "defeat";
}

/// <summary>Values of <see cref="ScreenView.Phase"/> while in a Match.</summary>
public static class MatchPhases
{
    public const string BetweenRounds = "between_rounds";
    public const string RoundRunning = "round_running";
}
