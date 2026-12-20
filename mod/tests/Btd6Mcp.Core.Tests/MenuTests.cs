using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Plans;
using Btd6Mcp.Testing;

namespace Btd6Mcp.Core.Tests;

/// <summary>Seam 1: menus, Match flow, Screens and popups through Dispatcher.Handle.</summary>
public class MenuTests
{
    private const string Menu = """
        {
          "screen": "main_menu",
          "newMatch": { "cash": 650, "lives": 1, "gameRound": 5, "gameEndRound": 99 },
          "maps": [ { "id": "Tutorial", "display": "Monkey Meadow" }, { "id": "TreeStump", "display": "Tree Stump" } ],
          "towerTypes": [ { "id": "DartMonkey", "name": "Dart Monkey", "cost": 255 },
                          { "id": "Quincy", "name": "Quincy", "kind": "hero", "cost": 540 },
                          { "id": "Gwendolin", "name": "Gwendolin", "kind": "hero", "cost": 725, "locked": true } ]
        }
        """;

    [Fact]
    public void Design_example_a_start_match_goes_pending_while_loading_and_await_finds_it_in_the_match()
    {
        var rig = new CoreRig(Menu);

        var first = rig.Run("start_match", """{"map":"Monkey Meadow","difficulty":"Hard","mode":"CHIMPS"}""", waitMs: 0);
        Assert.True(first.Ok, first.Raw);
        Assert.Equal("loading", (string?)first.Body["pending"]!["progress"]!["stage"]);
        Assert.Equal("loading", (string?)first.Body["screen"]!["id"]);

        var done = rig.Await(first.Ticket!);
        Assert.True(done.Ok, done.Raw);
        Assert.True((bool)done.Result!["started"]!);
        Assert.Equal("Tutorial", (string?)done.Result["map"]);
        Assert.Equal("in_match", (string?)done.Body["screen"]!["id"]);
        Assert.Equal("CHIMPS", (string?)done.Body["screen"]!["mode"]!["mode"]);
        Assert.Equal(650, (double)done.Body["board"]!["cash"]!);
        Assert.Equal(6, (int)done.Body["board"]!["round"]!);
        Assert.Empty(done.Body["board"]!["towers"]!.AsArray());
    }

    [Fact]
    public void Start_match_refuses_to_overwrite_a_save_unless_asked()
    {
        var rig = new CoreRig(Menu.Replace("\"screen\"", "\"saves\": {\"Tutorial\": 23}, \"screen\""));

        var refused = rig.Run("start_match", """{"map":"Monkey Meadow","difficulty":"Easy"}""");
        Assert.Equal("save_exists", refused.ErrorCode);
        Assert.Equal("Tutorial", (string?)refused.Body["error"]!["details"]!["map"]);
        Assert.Equal(23, (int)refused.Body["error"]!["details"]!["round"]!);
        Assert.Empty(rig.World.Actuated);

        var overwrite = rig.Run("start_match", """{"map":"Monkey Meadow","difficulty":"Easy","onSave":"overwrite"}""");
        Assert.True(overwrite.Ok, overwrite.Raw);
    }

    [Fact]
    public void Continue_save_resumes_on_the_saved_round()
    {
        var rig = new CoreRig(Menu.Replace("\"screen\"", "\"saves\": {\"TreeStump\": 23}, \"screen\""));

        var r = rig.Run("continue_save", """{"map":"tree stump"}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(23, (int)r.Result!["round"]!);
    }

    [Fact]
    public void A_menu_plan_inside_a_match_is_wrong_screen_and_suggests_quitting()
    {
        var rig = new CoreRig("""
            { "screen": "in_match", "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false },
              "match": { "cash": 650 } }
            """);

        var r = rig.Run("start_match", """{"map":"Monkey Meadow","difficulty":"Easy"}""");

        Assert.Equal("wrong_screen", r.ErrorCode);
        Assert.Equal("in_match", (string?)r.Body["error"]!["details"]!["actual"]);
        Assert.Equal("quit", (string?)r.Body["error"]!["details"]!["suggest"]);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void An_in_match_plan_on_a_menu_is_wrong_screen_and_suggests_starting_a_match()
    {
        var rig = new CoreRig(Menu);

        var r = rig.Run("place_tower", """{"towerType":"DartMonkey","at":{"x":0,"y":0}}""");

        Assert.Equal("wrong_screen", r.ErrorCode);
        Assert.Equal("""["in_match"]""", r.Body["error"]!["details"]!["expected"]!.ToJsonString());
        Assert.Equal("start_match", (string?)r.Body["error"]!["details"]!["suggest"]);
    }

    /// <summary>The Screens each Plan may start on, written out by hand from design §3.</summary>
    private static readonly Dictionary<string, string[]> StartsOn = new()
    {
        ["check_placement"] = new[] { "in_match" },
        ["place_tower"] = new[] { "in_match" },
        ["upgrade_tower"] = new[] { "in_match" },
        ["sell_tower"] = new[] { "in_match" },
        ["set_targeting"] = new[] { "in_match" },
        ["use_ability"] = new[] { "in_match" },
        ["hero_panel"] = new[] { "in_match" },
        ["use_power"] = new[] { "in_match" },
        ["place_insta"] = new[] { "in_match" },
        ["play_round"] = new[] { "in_match" },
        ["start_round"] = new[] { "in_match" },
        ["await"] = new[] { "in_match", "victory", "defeat" },
        ["set_speed"] = new[] { "in_match" },
        ["capture"] = new[] { "title", "main_menu", "map_select", "difficulty_select", "mode_select", "hero_select", "monkey_knowledge", "store", "other_menu", "in_match", "victory", "defeat" },
        ["press_popup"] = new[] { "title", "main_menu", "map_select", "difficulty_select", "mode_select", "hero_select", "monkey_knowledge", "store", "other_menu", "in_match", "victory", "defeat" },
        ["start_match"] = Menus,
        ["continue_save"] = Menus,
        ["choose_hero"] = Menus,
        ["purchase"] = Menus,
        ["restart"] = new[] { "in_match", "victory", "defeat" },
        ["quit"] = new[] { "in_match", "victory", "defeat" },
        ["freeplay"] = new[] { "victory" },
        ["defeat_continue"] = new[] { "defeat" },
    };

    /// <summary>Menu Plans start on any menu Screen, or on the title screen they route out of.</summary>
    private static string[] Menus => new[] { "title", "main_menu", "map_select", "difficulty_select", "mode_select", "hero_select", "monkey_knowledge", "store", "other_menu" };

    private static readonly string[] AllScreens =
        { "title", "main_menu", "map_select", "difficulty_select", "mode_select", "hero_select", "monkey_knowledge", "store", "other_menu", "in_match", "victory", "defeat" };

    [Fact]
    public void Every_plan_has_its_start_screens_written_down()
    {
        Assert.Equal(StartsOn.Keys.OrderBy(k => k), new PlanCatalog().All.Select(p => p.Name).OrderBy(k => k));
    }

    public static TheoryData<string, string> PlanAndScreen()
    {
        var d = new TheoryData<string, string>();
        foreach (var p in StartsOn.Keys) foreach (var s in AllScreens) d.Add(p, s);
        return d;
    }

    [Theory]
    [MemberData(nameof(PlanAndScreen))]
    public void A_plan_is_wrong_screen_exactly_where_it_may_not_start(string plan, string screen)
    {
        var rig = new CoreRig($$"""
            { "screen": "{{screen}}", "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false },
              "match": { "cash": 650 } }
            """);
        var args = (JsonObject)JsonNode.Parse(new PlanCatalog().Find(plan)!.ExampleArgs.ToJsonString())!;

        var r = rig.Run(plan, args, waitMs: 0);

        Assert.Equal(!StartsOn[plan].Contains(screen), r.ErrorCode == "wrong_screen");
    }

    [Fact]
    public void While_loading_a_plan_waits_up_to_ten_seconds_then_fails_not_settled()
    {
        var rig = new CoreRig("""{ "screen": "main_menu", "loadingFrames": -1 }""");
        var start = rig.Frames.Frame;

        var r = rig.Run("choose_hero", """{"hero":"Quincy"}""");

        Assert.Equal("not_settled", r.ErrorCode);
        Assert.True((bool)r.Body["error"]!["retryable"]!);
        Assert.Equal(1000, (int)r.Body["error"]!["details"]!["retryAfterMs"]!);
        Assert.InRange(rig.Frames.Frame - start, 600, 603);
    }

    [Fact]
    public void A_short_transition_is_waited_out()
    {
        var rig = new CoreRig(Menu.Replace("\"screen\"", "\"transitioningFrames\": 20, \"screen\""));

        var r = rig.Run("choose_hero", """{"hero":"quincy"}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("Quincy", rig.World.SelectedHero);
    }

    [Fact]
    public void Choose_hero_routes_to_the_hero_screen_and_refuses_a_locked_hero()
    {
        var rig = new CoreRig(Menu);

        Assert.True(rig.Run("choose_hero", """{"hero":"Quincy"}""").Ok);
        Assert.Equal("Quincy", rig.World.SelectedHero);
        Assert.Equal("hero_select", rig.World.ScreenId);

        var locked = rig.Run("choose_hero", """{"hero":"Gwendolin"}""");
        Assert.Equal("rejected_by_game", locked.ErrorCode);
        Assert.Equal("locked", (string?)locked.Body["error"]!["details"]!["reason"]);
    }

    [Fact]
    public void A_locked_heros_tile_is_refused_by_the_game_world_and_nothing_is_selected()
    {
        var rig = new CoreRig(Menu);

        var r = rig.Run("choose_hero", """{"hero":"Gwendolin"}""");

        Assert.Equal("rejected_by_game", r.ErrorCode);
        Assert.Equal("locked", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Equal("hero:Gwendolin", (string?)r.Body["error"]!["details"]!["path"]);
        Assert.Contains("Gwendolin is not unlocked", (string?)r.Body["error"]!["message"]);
        Assert.Equal(new[] { "hero:Gwendolin" }, rig.World.Pressed);
        Assert.Null(rig.World.SelectedHero);
    }

    [Fact]
    public void Choose_hero_presses_the_heros_tile_by_id_then_the_games_select_button()
    {
        var rig = new CoreRig(Menu.Replace("\"screen\"", "\"selectedHero\": \"Gwendolin\", \"screen\""));

        var r = rig.Run("choose_hero", """{"hero":"Quincy"}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(new[] { "hero:Quincy", "/Canvas/HeroDetailsScreen/HeroSelectCosts/SelectHero" }, rig.World.Pressed);
        Assert.Equal("Quincy", rig.World.SelectedHero);
        Assert.Equal("profile", (string?)r.Result!["confirmedBy"]);
        Assert.False((bool)r.Result["alreadySelected"]!);
    }

    [Fact]
    public void The_hero_screen_hides_the_select_button_for_the_selected_hero_as_the_game_does()
    {
        // Live, 58.2: once a Hero is the selected one, HeroSelectCosts lists no Button; "Selected" is plain text.
        var rig = new CoreRig(Menu.Replace("\"screen\"", "\"selectedHero\": \"Quincy\", \"screen\""));
        Assert.True(rig.Run("choose_hero", """{"hero":"Quincy"}""").Ok);

        var ui = rig.Observe("ui").Body["data"]!["ui"]!["buttons"]!.AsArray();

        Assert.DoesNotContain(ui, b => (string?)b!["path"] == "/Canvas/HeroDetailsScreen/HeroSelectCosts/SelectHero");
    }

    [Fact]
    public void Choosing_a_hero_selects_it_and_its_select_button_goes_away_as_seen_live()
    {
        var rig = new CoreRig(Menu);

        Assert.True(rig.Run("choose_hero", """{"hero":"Quincy"}""").Ok);

        var ui = rig.Observe("ui").Body["data"]!["ui"]!["buttons"]!.AsArray();
        Assert.DoesNotContain(ui, b => (string?)b!["path"] == "/Canvas/HeroDetailsScreen/HeroSelectCosts/SelectHero");
        Assert.Equal("Quincy", (string?)rig.Observe("profile").Body["data"]!["profile"]!["selectedHero"]);
    }

    [Fact]
    public void The_profile_lens_reports_the_selected_hero()
    {
        var rig = new CoreRig(Menu.Replace("\"screen\"", "\"selectedHero\": \"Quincy\", \"screen\""));

        Assert.Equal("Quincy", (string?)rig.Observe("profile").Body["data"]!["profile"]!["selectedHero"]);
    }

    private const string SelectedHeroDegraded =
        "\"degraded\": { \"lens.profile.selected_hero\": \"ProfileModel.primaryHero not found\" }, \"screen\"";

    [Fact]
    public void Without_the_selected_hero_read_the_rest_of_the_profile_stays_readable()
    {
        var rig = new CoreRig(Menu.Replace("\"screen\"", "\"selectedHero\": \"Quincy\", " + SelectedHeroDegraded));

        var profile = rig.Observe("profile").Body["data"]!["profile"]!;

        Assert.NotNull(profile["monkeyMoney"]);
        Assert.Null((string?)profile["selectedHero"]);
    }

    [Fact]
    public void Without_the_selected_hero_read_choose_hero_confirms_by_the_select_button_going_away()
    {
        var rig = new CoreRig(Menu.Replace("\"screen\"", SelectedHeroDegraded));

        var r = rig.Run("choose_hero", """{"hero":"Quincy"}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(new[] { "hero:Quincy", "/Canvas/HeroDetailsScreen/HeroSelectCosts/SelectHero" }, rig.World.Pressed);
        Assert.Equal("Quincy", rig.World.SelectedHero);
        Assert.Equal("select_button_gone", (string?)r.Result!["confirmedBy"]);
    }

    [Fact]
    public void Without_the_selected_hero_read_a_hero_showing_no_select_button_is_not_claimed_as_selected()
    {
        var rig = new CoreRig(Menu.Replace("\"screen\"", "\"selectedHero\": \"Quincy\", " + SelectedHeroDegraded));

        var r = rig.Run("choose_hero", """{"hero":"Quincy"}""");

        Assert.Equal("wait_timeout", r.ErrorCode);
        Assert.Contains("Select button", (string?)r.Body["error"]!["message"]);
        Assert.Equal(new[] { "hero:Quincy" }, rig.World.Pressed);
    }

    [Fact]
    public void Choose_hero_does_not_press_select_when_the_profile_already_has_the_hero_selected()
    {
        var rig = new CoreRig(Menu.Replace("\"screen\"", "\"selectedHero\": \"Quincy\", \"screen\""));

        var r = rig.Run("choose_hero", """{"hero":"Quincy"}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(new[] { "hero:Quincy" }, rig.World.Pressed);
        Assert.Equal("Quincy", rig.World.SelectedHero);
        Assert.True((bool)r.Result!["alreadySelected"]!);
        Assert.Equal("profile", (string?)r.Result["confirmedBy"]);
    }

    [Fact]
    public void Choose_hero_times_out_when_the_game_takes_the_press_but_the_profile_never_selects_the_hero()
    {
        // The second press is the select button: the game accepts it and nothing changes.
        var rig = new CoreRig(Menu.Replace("\"screen\"",
            "\"scripts\": [ { \"primitive\": \"PressButton\", \"nth\": 2, \"acceptOnly\": true } ], \"screen\""));

        var r = rig.Run("choose_hero", """{"hero":"Quincy"}""");

        Assert.Equal("wait_timeout", r.ErrorCode);
        Assert.Contains("Profile", (string?)r.Body["error"]!["message"]);
        Assert.Null(rig.World.SelectedHero);
    }

    [Fact]
    public void Without_the_profile_lens_choose_hero_confirms_by_the_select_button_going_away()
    {
        var rig = new CoreRig(Menu.Replace("\"screen\"", "\"degraded\": { \"lens.profile\": \"ProfileModel.monkeyMoney not found\" }, \"screen\""));

        var r = rig.Run("choose_hero", """{"hero":"Quincy"}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(new[] { "hero:Quincy", "/Canvas/HeroDetailsScreen/HeroSelectCosts/SelectHero" }, rig.World.Pressed);
        Assert.Equal("Quincy", rig.World.SelectedHero);
        Assert.Equal("select_button_gone", (string?)r.Result!["confirmedBy"]);
    }

    [Fact]
    public void Without_the_profile_lens_a_hero_showing_no_select_button_is_not_claimed_as_selected()
    {
        var rig = new CoreRig(Menu.Replace("\"screen\"", "\"selectedHero\": \"Quincy\", \"degraded\": { \"lens.profile\": \"ProfileModel.monkeyMoney not found\" }, \"screen\""));

        var r = rig.Run("choose_hero", """{"hero":"Quincy"}""");

        Assert.Equal("wait_timeout", r.ErrorCode);
        Assert.Contains("Select button", (string?)r.Body["error"]!["message"]);
        Assert.Equal(new[] { "hero:Quincy" }, rig.World.Pressed);
    }

    [Fact]
    public void Choose_hero_with_a_skin_is_unsupported_while_skin_buttons_are_not_pinned_and_presses_nothing()
    {
        // FakeWorld degrades hero_skin by default, as GameWorld does until a live run pins the skin buttons.
        var rig = new CoreRig(Menu);

        var r = rig.Run("choose_hero", """{"hero":"Quincy","skin":"Cyber Quincy"}""");

        Assert.Equal("unsupported", r.ErrorCode);
        Assert.Empty(rig.World.Pressed);
        Assert.Null(rig.World.SelectedHero);
    }

    [Fact]
    public void Start_match_with_a_hero_selects_it_on_the_hero_screen_before_loading()
    {
        var rig = new CoreRig(Menu);

        var first = rig.Run("start_match", """{"map":"Monkey Meadow","difficulty":"Hard","hero":"Quincy"}""", waitMs: 0);
        var done = first.Ticket is { } t ? rig.Await(t) : first;

        Assert.True(done.Ok, done.Raw);
        Assert.Equal(new[] { "hero:Quincy", "/Canvas/HeroDetailsScreen/HeroSelectCosts/SelectHero" }, rig.World.Pressed);
        Assert.Equal("Quincy", rig.World.SelectedHero);
        Assert.Equal("in_match", (string?)done.Body["screen"]!["id"]);
    }

    [Fact]
    public void Start_match_from_the_title_screen_presses_start_reaches_the_main_menu_then_loads_the_match()
    {
        var rig = new CoreRig(Menu.Replace("\"main_menu\"", "\"title\""));

        var r = rig.Run("start_match", """{"map":"Monkey Meadow","difficulty":"Hard","mode":"CHIMPS"}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(new[] { "title:start" }, rig.World.Pressed);
        Assert.Equal("in_match", (string?)r.Body["screen"]!["id"]);
        Assert.Equal("Tutorial", (string?)r.Result!["map"]);
    }

    [Fact]
    public void Choose_hero_from_the_title_screen_routes_through_the_main_menu()
    {
        var rig = new CoreRig(Menu.Replace("\"main_menu\"", "\"title\""));

        var r = rig.Run("choose_hero", """{"hero":"Quincy"}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("title:start", rig.World.Pressed[0]);
        Assert.Equal("Quincy", rig.World.SelectedHero);
        Assert.Equal("hero_select", rig.World.ScreenId);
    }

    [Fact]
    public void The_title_screen_is_reported_as_title()
    {
        var rig = new CoreRig(Menu.Replace("\"main_menu\"", "\"title\""));

        Assert.Equal("title", (string?)rig.Observe("screen").Body["screen"]!["id"]);
    }

    [Fact]
    public void Press_popup_waits_for_a_popup_that_takes_seconds_to_animate_out()
    {
        // Live, 58.2: the CHIMPS rules popup closed after OK, but more slowly than 60 frames,
        // so dismiss_popup wrongly answered "Timed out waiting for the popup to close".
        var rig = new CoreRig("""
            { "screen": "in_match", "popupCloseFrames": 150,
              "mode": { "map": "Tutorial", "difficulty": "Hard", "mode": "Clicks", "flaggable": false },
              "match": { "id": "m-1", "cash": 650 },
              "popup": { "title": "C.H.I.M.P.S.", "body": "The true test of a BTD master.", "buttons": ["OK"] } }
            """);

        var r = rig.Run("press_popup", """{"button":"OK"}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Null(r.Body["screen"]!["popup"]);
    }

    private const string ModdedClient = """
        { "screen": "title",
          "popup": { "title": "Modded Client", "body": "You are using a modified game client.", "buttons": ["Continue", "Logout", "Close Game"] } }
        """;

    [Fact]
    public void The_modded_client_popup_surfaces_as_unexpected_popup()
    {
        var rig = new CoreRig(ModdedClient);

        var r = rig.Run("start_match", """{"map":"Monkey Meadow","difficulty":"Easy"}""");

        Assert.Equal("unexpected_popup", r.ErrorCode);
        Assert.Equal("Modded Client", (string?)r.Body["error"]!["details"]!["title"]);
        Assert.Equal("""["Continue","Logout","Close Game"]""", r.Body["error"]!["details"]!["buttons"]!.ToJsonString());
        Assert.Equal("Modded Client", (string?)r.Body["screen"]!["popup"]!["title"]);
        Assert.Empty(rig.World.Pressed); // START is not pressed under the popup either
    }

    [Fact]
    public void The_modded_client_popup_says_it_is_an_account_decision()
    {
        var rig = new CoreRig(ModdedClient);

        var r = rig.Run("start_match", """{"map":"Monkey Meadow","difficulty":"Easy"}""");

        Assert.True((bool)r.Body["error"]!["details"]!["accountDecision"]!);
    }

    [Fact]
    public void Press_popup_on_the_modded_client_popup_without_the_users_decision_asks_for_it_and_presses_nothing()
    {
        var rig = new CoreRig(ModdedClient);

        var r = rig.Run("press_popup", """{"button":"Continue"}""");

        Assert.Equal("confirmation_required", r.ErrorCode);
        var details = r.Body["error"]!["details"]!;
        Assert.Equal("account_decision", (string?)details["reason"]);
        Assert.Equal("Modded Client", (string?)details["title"]);
        Assert.Equal("""["Continue","Logout","Close Game"]""", details["buttons"]!.ToJsonString());
        Assert.Contains("userDecision", r.Body["error"]!["message"]!.GetValue<string>());
        Assert.Empty(rig.World.Pressed);
        Assert.Empty(rig.World.Actuated);
        Assert.Equal("Modded Client", (string?)r.Body["screen"]!["popup"]!["title"]);
    }

    [Fact]
    public void Press_popup_on_the_modded_client_popup_with_the_users_decision_presses_exactly_that_button()
    {
        var rig = new CoreRig(ModdedClient);

        var r = rig.Run("press_popup", """{"button":"continue","userDecision":true}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(new[] { "popup:Continue" }, rig.World.Pressed);
        Assert.Equal("Continue", (string?)r.Result!["pressed"]);
        Assert.Null(r.Body["screen"]!["popup"]);
    }

    [Fact]
    public void Press_popup_with_user_decision_false_is_still_refused_on_an_account_decision()
    {
        var rig = new CoreRig(ModdedClient);

        var r = rig.Run("press_popup", """{"button":"Continue","userDecision":false}""");

        Assert.Equal("confirmation_required", r.ErrorCode);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void No_other_plan_presses_the_modded_client_popup_even_with_user_decision()
    {
        var rig = new CoreRig(ModdedClient);

        var r = rig.Run("start_match", """{"map":"Monkey Meadow","difficulty":"Easy","userDecision":true}""");

        Assert.Equal("unexpected_popup", r.ErrorCode);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void Press_popup_presses_a_named_button_of_an_ordinary_popup()
    {
        var rig = new CoreRig("""
            { "screen": "main_menu", "popup": { "title": "Daily Reward", "body": "Collect your reward", "buttons": ["Collect"] } }
            """);

        var r = rig.Run("press_popup", """{"button":"collect"}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("Collect", (string?)r.Result!["pressed"]);
        Assert.Equal(new[] { "popup:Collect" }, rig.World.Pressed); // no userDecision needed for an ordinary popup
        Assert.Null(r.Body["screen"]!["popup"]);
    }

    [Fact]
    public void Quit_leaves_the_match_for_the_main_menu_and_cancels_a_pending_wait()
    {
        var rig = new CoreRig("""
            { "screen": "in_match", "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false },
              "match": { "cash": 650, "roundRunning": true, "roundFramesLeft": 100000 } }
            """);
        var wait = rig.Run("await", """{"until":"round_end"}""", waitMs: 0);

        var quit = rig.Run("quit");
        Assert.True(quit.Ok, quit.Raw);
        Assert.Equal("main_menu", (string?)quit.Body["screen"]!["id"]);
        Assert.Null(quit.Body["board"]);

        Assert.Equal("match_quit", (string?)rig.Await(wait.Ticket!).Body["error"]!["details"]!["reason"]);
    }

    [Fact]
    public void Freeplay_continues_from_victory()
    {
        var rig = new CoreRig("""
            { "screen": "victory", "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false },
              "match": { "cash": 650, "gameRound": 40, "gameEndRound": 39 } }
            """);

        var r = rig.Run("freeplay");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(41, (int)r.Result!["round"]!);
        Assert.Equal("in_match", (string?)r.Body["screen"]!["id"]);
    }

    [Fact]
    public void Capture_returns_the_frame_and_a_world_to_pixel_fit()
    {
        var rig = new CoreRig(Menu);

        var r = rig.Run("capture");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("image/jpeg", (string?)r.Result!["mime"]);
        Assert.StartsWith("/9j/", (string?)r.Result["jpeg"]);
        // The fake camera: px = (x + 160) / 10, py = (120 - y) / 10, with the image origin top-left.
        Assert.Equal("[0.1,0,16,0,-0.1,12]", r.Result["worldToPixel"]!.ToJsonString());
        Assert.Equal(0, (double)r.Result["residualPx"]!);
    }
}
