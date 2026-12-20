using System.Linq;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Helpers;
using Btd6Mcp.Testing;

namespace Btd6Mcp.Core.Tests;

/// <summary>
/// Seam 1: the Profile levelling up mid-Match (live, 58.2). The game shows /LevelUpCanvas: a
/// "Level Up" page with a Next button, then a Monkey Knowledge page with no Button at all that a
/// player clicks anywhere to close. The Match is paused behind both until they are answered
/// (FakeWorld's belief; no Core code decides it).
/// </summary>
public class LevelUpTests
{
    private const string World = """
        {
          "screen": "in_match",
          "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false },
          "match": { "cash": 650, "lives": 200, "gameRound": 5, "roundFrames": 20, "roundCash": 100, "profileLevelUpAfterRound": 6 },
          "profile": { "knowledgePoints": 3 }
        }
        """;

    [Fact]
    public void A_profile_level_up_shows_a_knowledge_page_after_Next_that_blocks_rounds_until_Continue()
    {
        var rig = new CoreRig(World);
        Assert.True(rig.Run("play_round").Ok);
        Assert.Equal("Level Up", (string?)rig.Observe("screen").Body["screen"]!["popup"]!["title"]);

        var next = rig.Run("press_popup", """{"button":"Next"}""");

        Assert.True(next.Ok, next.Raw);
        var page = next.Body["screen"]!["popup"]!;
        Assert.Equal(UiPaths.KnowledgePointPage, (string?)page["title"]);
        Assert.Equal("""["Continue"]""", page["buttons"]!.ToJsonString());

        var blocked = rig.Run("start_round");

        Assert.Equal("unexpected_popup", blocked.ErrorCode);
        Assert.Equal(UiPaths.KnowledgePointPage, (string?)blocked.Body["error"]!["details"]!["title"]);
        Assert.DoesNotContain(rig.World.Actuated.Skip(1), p => p is Primitive.StartRound);

        var cont = rig.Run("press_popup", """{"button":"Continue"}""");

        Assert.True(cont.Ok, cont.Raw);
        Assert.Null(cont.Body["screen"]!["popup"]);
        Assert.True(rig.Run("start_round").Ok);
    }

    [Fact]
    public void The_knowledge_page_is_not_pressed_when_its_handler_is_degraded()
    {
        var rig = new CoreRig(World, degraded: new() { [CapabilityNames.LevelUpPages] = "LevelUpKnowledgeScreen.OnClick not found" });
        Assert.True(rig.Run("play_round").Ok);
        Assert.True(rig.Run("press_popup", """{"button":"Next"}""").Ok);
        var pressed = rig.World.Pressed.Count;

        var r = rig.Run("press_popup", """{"button":"Continue"}""");

        Assert.Equal("unsupported", r.ErrorCode);
        Assert.Equal(CapabilityNames.LevelUpPages, (string?)r.Body["error"]!["details"]!["capability"]);
        Assert.Contains("OnClick", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Equal(pressed, rig.World.Pressed.Count);
        Assert.Equal(UiPaths.KnowledgePointPage, (string?)r.Body["screen"]!["popup"]!["title"]);
    }

    [Fact]
    public void A_popup_with_no_button_the_mod_can_press_is_refused_and_nothing_is_pressed()
    {
        // A /LevelUpCanvas page the mod knows no handler for: reported, with no buttons.
        var rig = new CoreRig("""
            { "screen": "in_match",
              "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false },
              "match": { "cash": 650 },
              "popup": { "title": "Level Up", "body": "Something new!", "buttons": [] } }
            """);

        var r = rig.Run("press_popup", """{"button":"Continue"}""");

        Assert.Equal("rejected_by_game", r.ErrorCode);
        Assert.Equal(RejectionReasons.UiChanged, (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Contains("click", r.Body["error"]!["message"]!.GetValue<string>());
        Assert.Equal("[]", r.Body["error"]!["details"]!["buttons"]!.ToJsonString());
        Assert.Empty(rig.World.Pressed);
    }

    [Fact]
    public void A_wait_that_times_out_under_an_open_popup_names_it_and_every_button_without_choosing_one()
    {
        var rig = new CoreRig("""
            { "screen": "in_match",
              "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false },
              "match": { "cash": 650 },
              "popup": { "title": "Tower Unlocked", "body": "Pick one", "buttons": ["Unlock", "Later"] },
              "scripts": [ { "primitive": "PressButton", "never": true } ] }
            """);

        var r = rig.Run("press_popup", """{"button":"Later"}""");

        Assert.Equal("wait_timeout", r.ErrorCode);
        var message = r.Body["error"]!["message"]!.GetValue<string>();
        Assert.Contains("\"Tower Unlocked\"", message);
        Assert.Contains("dismiss_popup with one of: Unlock, Later", message);
        Assert.DoesNotContain("{\"button\"", message);
        var popup = r.Body["error"]!["details"]!["popup"]!;
        Assert.Equal("Tower Unlocked", (string?)popup["title"]);
        Assert.Null(popup["accountDecision"]);
        Assert.Null(popup["pressed"]);
    }

    [Fact]
    public void A_wait_that_times_out_under_an_account_decision_popup_says_so_in_its_details()
    {
        var rig = new CoreRig("""
            { "screen": "title",
              "popup": { "title": "Modded Client", "body": "A modded client was detected.", "buttons": ["Continue", "Logout", "Close Game"] },
              "scripts": [ { "primitive": "PressButton", "never": true } ] }
            """);

        var r = rig.Run("press_popup", """{"button":"Continue","userDecision":true}""");

        Assert.Equal("wait_timeout", r.ErrorCode);
        Assert.True((bool)r.Body["error"]!["details"]!["popup"]!["accountDecision"]!);
        Assert.Contains("ask the user", r.Body["error"]!["message"]!.GetValue<string>());
    }

    [Fact]
    public void A_press_that_does_not_close_the_page_tells_the_caller_to_ask_the_user_instead_of_pressing_again()
    {
        var rig = new CoreRig(World.Replace("\"profile\":", "\"scripts\": [ { \"primitive\": \"PressButton\", \"nth\": 2, \"acceptOnly\": true } ], \"profile\":"));
        Assert.True(rig.Run("play_round").Ok);
        Assert.True(rig.Run("press_popup", """{"button":"Next"}""").Ok);

        var r = rig.Run("press_popup", """{"button":"Continue"}""");

        Assert.Equal("wait_timeout", r.ErrorCode);
        var message = r.Body["error"]!["message"]!.GetValue<string>();
        Assert.Contains("did not close it", message);
        Assert.Contains("ask the user to click through it", message);
        Assert.DoesNotContain("dismiss_popup", message);
        Assert.Equal("Continue", (string?)r.Body["error"]!["details"]!["popup"]!["pressed"]);
    }
}
