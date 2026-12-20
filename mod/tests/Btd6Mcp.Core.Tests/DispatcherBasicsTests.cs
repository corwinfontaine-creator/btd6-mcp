using System.Text.Json.Nodes;
using Btd6Mcp.Testing;

namespace Btd6Mcp.Core.Tests;

/// <summary>Seam 1: Core through Dispatcher.Handle, over FakeWorld and ManualFrames.</summary>
public class DispatcherBasicsTests
{
    private const string InMatch = """
        {
          "screen": "in_match", "phase": "between_rounds",
          "mode": { "map": "Tutorial", "difficulty": "Hard", "mode": "CHIMPS", "flaggable": false },
          "match": { "cash": 650, "lives": 1, "gameRound": 5, "gameEndRound": 99 },
          "towerTypes": [ { "id": "DartMonkey", "name": "Dart Monkey", "cost": 255,
                            "upgrades": [[140, 220, 300, 1800, 15000], [115, 190, 400, 7000, 45500], [85, 230, 520, 2500, 32000]] } ],
          "towers": [ { "id": 7, "type": "DartMonkey", "tiers": "0-0-0", "at": { "x": -40, "y": 20 }, "invested": 255 } ]
        }
        """;

    [Fact]
    public void Hello_lists_the_plans_with_their_kinds_lenses_and_capabilities()
    {
        var rig = new CoreRig(InMatch, degraded: new() { ["prim.Prime.shop_item"] = "InputManager.PrimeTowerShopItem not found" });

        var reply = rig.Send("hello", "{}");

        Assert.Equal(200, reply.Status);
        Assert.Equal("1.10", (string?)reply.Body["protocol"]);
        Assert.Equal("s-test", (string?)reply.Body["session"]);
        var plans = reply.Body["plans"]!.AsArray();
        Assert.Contains(plans, p => (string?)p!["name"] == "place_tower" && (string?)p["kind"] == "action");
        Assert.Contains(plans, p => (string?)p!["name"] == "purchase" && (string?)p["kind"] == "purchase");
        Assert.Contains(plans, p => (string?)p!["name"] == "await" && (string?)p["kind"] == "wait");
        Assert.Contains(plans, p => (string?)p!["name"] == "check_placement" && (string?)p["kind"] == "read");
        Assert.Equal(12, reply.Body["lenses"]!.AsArray().Count);
        Assert.Equal("InputManager.PrimeTowerShopItem not found",
            (string?)reply.Body["capabilities"]!["prim.Prime.shop_item"]!["degraded"]);
    }

    [Fact]
    public void Hello_says_when_try_unproven_has_switched_on_unproven_ability_targets()
    {
        var on = new CoreRig(InMatch, host: CoreRig.TestHost with { TryUnproven = true });

        Assert.True((bool)on.Send("hello", "{}").Body["tryUnproven"]!);
        Assert.Null(new CoreRig(InMatch).Send("hello", "{}").Body["tryUnproven"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2.0")]
    [InlineData("banana")]
    public void A_missing_or_other_major_protocol_is_426(string? header)
    {
        var rig = new CoreRig(InMatch);

        var reply = rig.Send("hello", "{}", protocolHeader: header);

        Assert.Equal(426, reply.Status);
        Assert.Equal("protocol_mismatch", (string?)reply.Body["code"]);
    }

    [Fact]
    public void A_newer_minor_of_the_same_major_is_accepted()
    {
        var rig = new CoreRig(InMatch);
        Assert.Equal(200, rig.Send("hello", "{}", protocolHeader: "1.10").Status);
    }

    [Fact]
    public void Observe_board_in_a_match_returns_the_board_with_rounds_counted_from_one()
    {
        var rig = new CoreRig(InMatch);

        var reply = rig.Send("observe", """{"lenses":["board"]}""");

        Assert.Equal(200, reply.Status);
        Assert.True((bool)reply.Body["ok"]!);
        Assert.Equal("in_match", (string?)reply.Body["screen"]!["id"]);
        // gameRound 5 (0-based, as GetCurrentRound) is Round 6 for the player; end 99 is Round 100.
        Assert.Equal(6, (int)reply.Body["board"]!["round"]!);
        Assert.Equal(100, (int)reply.Body["board"]!["lastRound"]!);
        Assert.Equal(6, (int)reply.Body["data"]!["board"]!["round"]!);
        Assert.Equal(650, (double)reply.Body["board"]!["cash"]!);
        var tower = reply.Body["board"]!["towers"]![0]!;
        Assert.Equal(7, (int)tower["id"]!);
        Assert.Equal("0-0-0", (string?)tower["tiers"]);
        Assert.Equal("[140,115,85]", tower["next"]!.ToJsonString());
        Assert.True((bool)reply.Body["match"]!["actionsAllowed"]!);
    }

    [Fact]
    public void Observe_on_a_menu_attaches_no_board()
    {
        var rig = new CoreRig("""{ "screen": "main_menu" }""");

        var reply = rig.Send("observe", """{"lenses":["screen"]}""");

        Assert.Equal("main_menu", (string?)reply.Body["screen"]!["id"]);
        Assert.Null(reply.Body["board"]);
        Assert.Equal("main_menu", (string?)reply.Body["data"]!["screen"]!["id"]);
    }

    [Theory]
    [InlineData("map", "title")]
    [InlineData("match", "main_menu")]
    [InlineData("board", "store")]
    [InlineData("hero", "title")]
    public void Observe_an_in_match_lens_outside_a_match_is_wrong_screen(string lens, string screen)
    {
        var rig = new CoreRig($$"""{ "screen": "{{screen}}" }""");

        var reply = rig.Send("observe", $$"""{"lenses":["{{lens}}"]}""");

        Assert.Equal(200, reply.Status);
        Assert.Equal("wrong_screen", reply.ErrorCode);
        var details = reply.Body["error"]!["details"]!;
        Assert.Equal("""["in_match"]""", details["expected"]!.ToJsonString());
        Assert.Equal(screen, (string?)details["actual"]);
        Assert.Equal("start_match", (string?)details["suggest"]);
        Assert.Null(reply.Body["data"]);
        Assert.Equal(screen, (string?)reply.Body["screen"]!["id"]);
    }

    [Fact]
    public void Observe_tower_and_placement_outside_a_match_are_wrong_screen()
    {
        var rig = new CoreRig("""{ "screen": "main_menu" }""");

        Assert.Equal("wrong_screen", rig.Send("observe", """{"lenses":["tower","hero"],"args":{"tower":7}}""").ErrorCode);
        Assert.Equal("wrong_screen",
            rig.Send("observe", """{"lenses":["placement"],"args":{"placement":{"type":"DartMonkey","x":0,"y":0}}}""").ErrorCode);
    }

    [Fact]
    public void Observe_menu_lenses_still_work_outside_a_match()
    {
        var rig = new CoreRig("""{ "screen": "title" }""");

        var reply = rig.Send("observe", """{"lenses":["screen","profile","inventory","tower_types"]}""");

        Assert.True(reply.Ok, reply.Raw);
    }

    [Fact]
    public void Observe_match_lenses_work_on_the_victory_screen()
    {
        var rig = new CoreRig(InMatch.Replace("\"in_match\"", "\"victory\""));

        var reply = rig.Send("observe", """{"lenses":["match","board","map"]}""");

        Assert.True(reply.Ok, reply.Raw);
    }

    [Fact]
    public void Check_placement_outside_a_match_suggests_start_match_even_on_the_title_screen()
    {
        var rig = new CoreRig("""{ "screen": "title" }""");

        var reply = rig.Run("check_placement", """{"towerType":"DartMonkey","at":{"x":0,"y":0}}""");

        Assert.Equal("wrong_screen", reply.ErrorCode);
        Assert.Equal("start_match", (string?)reply.Body["error"]!["details"]!["suggest"]);
    }

    [Fact]
    public void Observe_an_unknown_lens_is_400_with_a_json_pointer()
    {
        var rig = new CoreRig(InMatch);

        var reply = rig.Send("observe", """{"lenses":["board","cheats"]}""");

        Assert.Equal(400, reply.Status);
        Assert.Equal("bad_request", (string?)reply.Body["code"]);
        Assert.Equal("/lenses/1", (string?)reply.Body["details"]!["errors"]![0]!["pointer"]);
    }

    [Fact]
    public void Malformed_json_is_400_and_an_unknown_endpoint_is_404()
    {
        var rig = new CoreRig(InMatch);

        Assert.Equal(400, rig.Send("observe", "{not json").Status);
        Assert.Equal(404, rig.Send("teleport", "{}").Status);
    }

    [Fact]
    public void Run_an_unknown_plan_is_404_unknown_plan()
    {
        var rig = new CoreRig(InMatch);

        var reply = rig.Send("run", """{"plan":"add_cash","args":{}}""");

        Assert.Equal(404, reply.Status);
        Assert.Equal("unknown_plan", (string?)reply.Body["code"]);
    }
}
