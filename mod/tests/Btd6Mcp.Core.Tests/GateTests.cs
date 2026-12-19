using System.Linq;
using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Plans;
using Btd6Mcp.Testing;

namespace Btd6Mcp.Core.Tests;

/// <summary>ADR 0005 through Dispatcher.Handle: only Flaggable Modes refuse, and only Actions and Purchases.</summary>
public class GateTests
{
    /// <summary>A race: flaggable, in a Match with a Round running, everything a Read needs present.</summary>
    private const string Race = """
        {
          "screen": "in_match",
          "mode": { "map": "Tutorial", "difficulty": "Medium", "mode": "Race", "flaggable": true },
          "lobbyModes": { "main_menu": { "map": "Tutorial", "difficulty": "Medium", "mode": "Race", "flaggable": true } },
          "match": { "cash": 2310, "lives": 87, "gameRound": 13, "roundRunning": true, "roundFramesLeft": 40 },
          "towerTypes": [ { "id": "DartMonkey", "name": "Dart Monkey", "cost": 200 },
                          { "id": "NinjaMonkey", "name": "Ninja Monkey", "cost": 400 } ],
          "towers": [ { "id": 7, "type": "DartMonkey", "at": { "x": -40, "y": 20 } } ],
          "powers": [ { "id": "CashDrop", "name": "Cash Drop", "count": 2 } ]
        }
        """;

    public static TheoryData<string> PlanNames(params PlanKind[] kinds)
    {
        var data = new TheoryData<string>();
        foreach (var p in new PlanCatalog().All.Where(p => kinds.Contains(p.Kind))) data.Add(p.Name);
        return data;
    }

    public static TheoryData<string> ActingPlans => PlanNames(PlanKind.Action, PlanKind.Purchase);
    public static TheoryData<string> ReadingPlans => PlanNames(PlanKind.Read, PlanKind.Wait);

    [Theory]
    [MemberData(nameof(ActingPlans))]
    public void Every_action_or_purchase_plan_in_a_flaggable_mode_actuates_no_action_primitive(string plan)
    {
        var rig = new CoreRig(Race);
        var spec = new PlanCatalog().Find(plan)!;

        var r = rig.Run(plan, (JsonObject)JsonNode.Parse(spec.ExampleArgs.ToJsonString())!, confirm: true, quoteId: "q1");

        Assert.Equal("refused_flaggable_mode", r.ErrorCode);
        Assert.Empty(rig.World.ActuatedActions);
        Assert.True((bool)r.Body["error"]!["details"]!["readsAllowed"]!);
    }

    [Theory]
    [MemberData(nameof(ReadingPlans))]
    public void Every_read_and_wait_plan_in_a_flaggable_mode_succeeds(string plan)
    {
        var rig = new CoreRig(Race);
        var spec = new PlanCatalog().Find(plan)!;

        var r = rig.Run(plan, (JsonObject)JsonNode.Parse(spec.ExampleArgs.ToJsonString())!);

        Assert.True(r.Ok, r.Raw);
        Assert.Empty(rig.World.ActuatedActions);
    }

    [Fact]
    public void Design_example_c_a_race_refuses_place_tower_and_still_attaches_the_board()
    {
        var rig = new CoreRig(Race);

        var r = rig.Run("place_tower", """{"towerType":"Ninja Monkey","at":{"x":10,"y":-30}}""");

        Assert.Equal(200, r.Status);
        Assert.Equal("refused_flaggable_mode", r.ErrorCode);
        Assert.Equal("Race", (string?)r.Body["error"]!["details"]!["mode"]);
        Assert.True((bool)r.Body["screen"]!["mode"]!["flaggable"]!);
        Assert.Equal(14, (int)r.Body["board"]!["round"]!);
        Assert.Equal(87, (int)r.Body["board"]!["lives"]!);
        Assert.Equal(2310, (double)r.Body["board"]!["cash"]!);
        Assert.False((bool)r.Body["match"]!["actionsAllowed"]!);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void Reads_in_a_race_work()
    {
        var rig = new CoreRig(Race);
        var r = rig.Observe("board", "match");
        Assert.True(r.Ok);
        Assert.False((bool)r.Body["data"]!["match"]!["actionsAllowed"]!);
    }

    [Fact]
    public void A_menu_plan_that_lands_in_a_race_lobby_is_stopped_at_its_next_primitive()
    {
        // Opening the store lands in a lobby whose Mode is flaggable; the Plan's next primitive is refused by GatedWorld.
        var rig = new CoreRig("""
            {
              "screen": "main_menu",
              "lobbyOnOpen": { "store": { "map": "Tutorial", "difficulty": "Medium", "mode": "Race", "flaggable": true } },
              "profile": { "monkeyMoney": 5000 },
              "shelf": [ { "kind": "power", "id": "CashDrop", "name": "Cash Drop", "price": 300 } ]
            }
            """);

        var r = rig.Run("purchase", """{"item":{"kind":"power","id":"Cash Drop"}}""");

        Assert.Equal("refused_flaggable_mode", r.ErrorCode);
        Assert.Equal(new[] { "OpenMenu" }, rig.World.Actuated.Select(p => p.GetType().Name));
    }
}
