using System.Linq;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Helpers;
using Btd6Mcp.Testing;

namespace Btd6Mcp.Core.Tests;

/// <summary>
/// Seam 1: the Profile levelling up mid-Match (live, 58.2). The game shows /LevelUpCanvas: a
/// "Level Up" page with a Next button, then a Monkey Knowledge page with no Button at all that a
/// player clicks anywhere to close. The Match is paused behind both until they are answered.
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
        Assert.Equal(4, (int)rig.Observe("profile").Body["data"]!["profile"]!["knowledgePoints"]!);
        Assert.True(rig.Run("start_round").Ok);
    }

    [Fact]
    public void The_Match_stays_paused_behind_the_level_up_pages()
    {
        // Auto-start on: without the pause the next Rounds would run and end behind the pages.
        var rig = new CoreRig(World.Replace("\"roundCash\": 100,", "\"roundCash\": 100, \"autoStart\": true,"));
        Assert.True(rig.Run("play_round").Ok);
        var round = (int)rig.Observe("board").Body["board"]!["round"]!;

        rig.Step(600);

        Assert.Equal(round, (int)rig.Observe("board").Body["board"]!["round"]!);
        Assert.NotNull(rig.Observe("screen").Body["screen"]!["popup"]);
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
        Assert.Empty(rig.World.Pressed);
    }

    [Fact]
    public void A_wait_that_times_out_under_an_open_popup_names_it_and_the_dismiss_popup_call()
    {
        var rig = new CoreRig("""
            { "screen": "in_match",
              "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false },
              "match": { "cash": 650 },
              "popup": { "title": "Level Up", "body": "Rank 12", "buttons": ["Next"] },
              "scripts": [ { "primitive": "PressButton", "never": true } ] }
            """);

        var r = rig.Run("press_popup", """{"button":"Next"}""");

        Assert.Equal("wait_timeout", r.ErrorCode);
        var message = r.Body["error"]!["message"]!.GetValue<string>();
        Assert.Contains("\"Level Up\"", message);
        Assert.Contains("dismiss_popup", message);
        Assert.Equal("Level Up", (string?)r.Body["error"]!["details"]!["popup"]!["title"]);
    }
}
