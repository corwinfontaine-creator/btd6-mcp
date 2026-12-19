using System.Linq;
using Btd6Mcp.Testing;

namespace Btd6Mcp.Core.Tests;

/// <summary>
/// Seam 1: Match-flow Plans across real-length loads (live, 58.2: 2-10 s, hundreds of frames). They
/// wait on the Screen, not on the primitive's receipt, until their own deadline.
/// </summary>
public class LoadTests
{
    private const string Menu = """
        {
          "screen": "main_menu",
          "loadFrames": 300,
          "saves": { "TreeStump": 23 },
          "maps": [ { "id": "Tutorial", "display": "Monkey Meadow" }, { "id": "TreeStump", "display": "Tree Stump" } ]
        }
        """;

    private const string ModdedClient = """
        { "title": "Modded Client", "body": "Mods detected.", "buttons": ["Continue", "Logout", "Close Game"] }
        """;

    private static string With(string world, string extra) => world.Replace("\"screen\"", extra + ", \"screen\"");

    [Fact]
    public void Continue_save_waits_through_a_load_whose_receipt_is_slower_than_30_frames()
    {
        var rig = new CoreRig(With(Menu, """ "scripts": [ { "primitive": "ContinueSave", "frames": 90 } ] """));

        var r = rig.Run("continue_save", """{"map":"Tree Stump"}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(23, (int)r.Result!["round"]!);
        Assert.Equal("in_match", (string?)r.Body["screen"]!["id"]);
    }

    [Fact]
    public void A_long_load_reports_loading_progress_while_it_runs()
    {
        var rig = new CoreRig(With(Menu, """ "scripts": [ { "primitive": "LoadMatch", "frames": 90 } ] """));

        var first = rig.Run("start_match", """{"map":"Monkey Meadow","difficulty":"Easy"}""", waitMs: 0);

        Assert.True(first.Ok, first.Raw);
        Assert.True(first.Body["pending"] is not null, first.Raw);
        Assert.Equal("loading", (string?)first.Body["pending"]!["progress"]!["stage"]);
        var done = rig.Await(first.Ticket!);
        Assert.True(done.Ok, done.Raw);
        Assert.Equal("in_match", (string?)done.Body["screen"]!["id"]);
    }

    [Fact]
    public void Start_match_from_the_title_waits_through_the_title_load_and_the_match_load()
    {
        var rig = new CoreRig(With(Menu.Replace("\"main_menu\"", "\"title\""),
            """ "scripts": [ { "primitive": "LoadMatch", "frames": 90 } ] """));

        var r = rig.Run("start_match", """{"map":"Monkey Meadow","difficulty":"Easy"}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(new[] { "PressButton", "LoadMatch" }, rig.World.Actuated.Select(p => p.GetType().Name));
    }

    [Fact]
    public void An_account_decision_popup_during_the_load_ends_the_plan_as_unexpected_popup_not_a_timeout()
    {
        var rig = new CoreRig(With(Menu.Replace("\"main_menu\"", "\"title\""),
            $$""" "loadPopup": { "afterFrames": 100, "popup": {{ModdedClient}} } """));

        var r = rig.Run("start_match", """{"map":"Monkey Meadow","difficulty":"Easy"}""");

        Assert.Equal("unexpected_popup", r.ErrorCode);
        Assert.True((bool)r.Body["error"]!["details"]!["accountDecision"]!);
        Assert.Equal(new[] { "PressButton" }, rig.World.Actuated.Select(p => p.GetType().Name));
    }

    [Fact]
    public void The_users_decision_on_a_popup_that_appeared_mid_load_is_pressed_while_the_load_is_still_paused()
    {
        // Live, 58.2: START → loading → Modded Client popup on top of the loading Screen, which then never
        // settles until the popup is answered. press_popup must not wait for a settle the popup itself blocks.
        var rig = new CoreRig(With(Menu.Replace("\"main_menu\"", "\"title\""),
            $$""" "loadPopup": { "afterFrames": 100, "popup": {{ModdedClient}} } """));
        Assert.Equal("unexpected_popup", rig.Run("start_match", """{"map":"Monkey Meadow","difficulty":"Easy"}""").ErrorCode);

        var r = rig.Run("press_popup", """{"button":"Continue","userDecision":true}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("popup:Continue", rig.World.Pressed.Last());
    }

    [Fact]
    public void A_popup_button_that_is_not_interactable_yet_is_pressed_once_the_popup_has_finished_opening()
    {
        // Live, 58.2: pressed the instant the Modded Client popup appears, its buttons are still
        // animating in and refuse (not_ready). The press is retried briefly instead of failing.
        var rig = new CoreRig(With(Menu.Replace("\"main_menu\"", "\"title\""),
            $$""" "loadPopup": { "afterFrames": 100, "popup": {{ModdedClient}} }, "scripts": [ { "primitive": "PressButton", "nth": 2, "reject": "not_ready" } ] """));
        Assert.Equal("unexpected_popup", rig.Run("start_match", """{"map":"Monkey Meadow","difficulty":"Easy"}""").ErrorCode);

        var r = rig.Run("press_popup", """{"button":"Continue","userDecision":true}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("popup:Continue", rig.World.Pressed.Last());
    }

    private const string InMatch = """
        { "screen": "in_match", "loadFrames": 300,
          "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false },
          "match": { "id": "m-old", "cash": 650 } }
        """;

    [Fact]
    public void Restart_with_a_slow_receipt_waits_for_the_new_match_not_the_old_one()
    {
        var rig = new CoreRig(With(InMatch, """ "scripts": [ { "primitive": "Restart", "frames": 40 } ] """));

        var r = rig.Run("restart");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("m-old", (string?)r.Result!["previousMatchId"]);
        Assert.NotNull((string?)r.Result!["matchId"]);
        Assert.NotEqual("m-old", (string?)r.Result!["matchId"]);
    }

    [Fact]
    public void Quit_with_a_slow_receipt_waits_for_the_main_menu()
    {
        var rig = new CoreRig(With(InMatch, """ "scripts": [ { "primitive": "QuitToMenu", "frames": 40 } ] """));

        var r = rig.Run("quit");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("main_menu", (string?)r.Body["screen"]!["id"]);
    }
}
