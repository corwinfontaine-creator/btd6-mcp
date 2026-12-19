using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Testing;

namespace Btd6Mcp.Core.Tests;

/// <summary>Seam 1: the two-phase Purchases (design §4 b) and prime-then-commit consumption.</summary>
public class PurchaseTests
{
    private const string Shop = """
        {
          "screen": "main_menu",
          "profile": { "monkeyMoney": 1000, "knowledgePoints": 4 },
          "shelf": [ { "kind": "monkey_knowledge", "id": "MoreCash", "name": "More Cash", "price": 1 },
                     { "kind": "monkey_knowledge", "id": "BigBloonSabotage", "name": "Big Bloon Sabotage", "price": 9 } ]
        }
        """;

    private const string Item = """{"item":{"kind":"monkey_knowledge","id":"More Cash"}}""";

    private static bool PressedBuy(CoreRig rig) => rig.World.Pressed.Any(p => p.EndsWith("/BuyButton"));

    /// <summary>The item kinds the MCP tool's schema offers (protocol/schema/purchase.json).</summary>
    public static TheoryData<string> SchemaItemKinds()
    {
        var schema = JsonNode.Parse(File.ReadAllText(Path.Combine(Scenarios.ProtocolDir(), "schema", "purchase.json")))!;
        var d = new TheoryData<string>();
        foreach (var k in schema["properties"]!["item"]!["properties"]!["kind"]!["enum"]!.AsArray()) d.Add((string)k!);
        return d;
    }

    [Theory]
    [MemberData(nameof(SchemaItemKinds))]
    public void Every_item_kind_in_the_tool_schema_is_accepted_by_the_purchase_plan(string kind)
    {
        var rig = new CoreRig(Shop, degraded: new() { [CapabilityNames.Shop(kind)] = "not pinned live" });

        var reply = rig.Send("run", $$$"""{"plan":"purchase","args":{"item":{"kind":"{{{kind}}}","id":"Anything"}},"confirm":false}""");

        Assert.Equal(200, reply.Status);
        Assert.Equal("unsupported", (string?)reply.Body["error"]!["code"]);
        Assert.Equal(CapabilityNames.Shop(kind), (string?)reply.Body["error"]!["details"]!["capability"]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void A_purchase_quantity_other_than_one_is_a_bad_request_and_presses_nothing(int quantity)
    {
        var rig = new CoreRig(Shop);

        var reply = rig.Send("run", $$$"""{"plan":"purchase","args":{"item":{"kind":"monkey_knowledge","id":"More Cash","quantity":{{{quantity}}}}},"confirm":true}""");

        Assert.Equal(400, reply.Status);
        Assert.Equal("bad_request", (string?)reply.Body["code"]);
        Assert.Equal("/args/item/quantity", (string?)reply.Body["details"]!["errors"]![0]!["pointer"]);
        Assert.Empty(rig.World.Pressed);
    }

    [Fact]
    public void A_purchase_quantity_of_one_is_the_same_as_none()
    {
        var rig = new CoreRig(Shop);

        var r = rig.Run("purchase", """{"item":{"kind":"monkey_knowledge","id":"More Cash","quantity":1}}""", confirm: false);

        Assert.Equal("confirmation_required", r.ErrorCode);
        Assert.Equal(1, (double)r.Body["error"]!["details"]!["quote"]!["price"]!);
    }

    [Fact]
    public void Design_example_b_the_first_call_quotes_and_buys_nothing()
    {
        var rig = new CoreRig(Shop);

        var r = rig.Run("purchase", Item, confirm: false);

        Assert.Equal("confirmation_required", r.ErrorCode);
        var q = r.Body["error"]!["details"]!["quote"]!;
        Assert.Equal("""{"quoteId":"q1","item":"MoreCash","price":1,"currency":"KnowledgePoints","balance":4,"balanceAfter":3,"expiresInSec":120}""",
            q.ToJsonString());
        Assert.Equal("monkey_knowledge", (string?)r.Body["screen"]!["id"]);
        Assert.False(PressedBuy(rig));
    }

    [Fact]
    public void Design_example_b_the_second_call_with_the_quote_buys_through_the_games_own_popup()
    {
        var rig = new CoreRig(Shop);
        rig.Run("purchase", Item, confirm: false);

        var r = rig.Run("purchase", Item, confirm: true, quoteId: "q1");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("""{"item":"MoreCash","kind":"monkey_knowledge","spent":1,"currency":"KnowledgePoints","balanceBefore":4,"balanceAfter":3,"owned":true}""",
            r.Result!.ToJsonString());
        Assert.Contains("popup:Yes", rig.World.Pressed);
    }

    [Fact]
    public void Confirm_without_a_quote_id_is_confirmation_required_never_a_blind_buy()
    {
        var rig = new CoreRig(Shop);

        var r = rig.Run("purchase", Item, confirm: true);

        Assert.Equal("confirmation_required", r.ErrorCode);
        Assert.False(PressedBuy(rig));
    }

    [Fact]
    public void A_quote_is_single_use()
    {
        var rig = new CoreRig(Shop.Replace("\"knowledgePoints\": 4", "\"knowledgePoints\": 40"));
        rig.Run("purchase", """{"item":{"kind":"monkey_knowledge","id":"Big Bloon Sabotage"}}""");
        Assert.True(rig.Run("purchase", """{"item":{"kind":"monkey_knowledge","id":"Big Bloon Sabotage"}}""", confirm: true, quoteId: "q1").Ok);

        var again = rig.Run("purchase", Item, confirm: true, quoteId: "q1");

        Assert.Equal("confirmation_required", again.ErrorCode);
    }

    [Fact]
    public void A_quote_for_another_item_does_not_buy_this_one()
    {
        var rig = new CoreRig(Shop.Replace("\"knowledgePoints\": 4", "\"knowledgePoints\": 40"));
        rig.Run("purchase", """{"item":{"kind":"monkey_knowledge","id":"Big Bloon Sabotage"}}""");

        var r = rig.Run("purchase", Item, confirm: true, quoteId: "q1");

        Assert.Equal("confirmation_required", r.ErrorCode);
        Assert.False(PressedBuy(rig));
    }

    [Fact]
    public void A_moved_price_is_price_changed_with_a_fresh_quote_and_nothing_pressed()
    {
        var rig = new CoreRig(Shop);
        rig.Run("purchase", Item);
        rig.World.Apply(new JsonObject { ["op"] = "setShelfPrice", ["id"] = "MoreCash", ["price"] = 2 });

        var r = rig.Run("purchase", Item, confirm: true, quoteId: "q1");

        Assert.Equal("price_changed", r.ErrorCode);
        Assert.Equal(2, (double)r.Body["error"]!["details"]!["quote"]!["price"]!);
        Assert.Equal("q2", (string?)r.Body["error"]!["details"]!["quote"]!["quoteId"]);
        Assert.False(PressedBuy(rig));
    }

    [Fact]
    public void A_quote_older_than_120_seconds_is_expired_and_nothing_is_bought()
    {
        var rig = new CoreRig(Shop);
        rig.Run("purchase", Item);
        rig.Step(121 * 60);

        var r = rig.Run("purchase", Item, confirm: true, quoteId: "q1");

        Assert.Equal("quote_expired", r.ErrorCode);
        Assert.NotNull(r.Body["error"]!["details"]!["quote"]!["quoteId"]);
        Assert.False(PressedBuy(rig));
    }

    [Fact]
    public void Leaving_the_shop_clears_its_quotes()
    {
        var rig = new CoreRig(Shop);
        rig.Run("purchase", Item);
        rig.World.Apply(new JsonObject { ["op"] = "setScreen", ["value"] = "main_menu" });
        rig.Observe("screen");

        var r = rig.Run("purchase", Item, confirm: true, quoteId: "q1");

        Assert.Equal("confirmation_required", r.ErrorCode);
        Assert.Equal("q2", (string?)r.Body["error"]!["details"]!["quote"]!["quoteId"]);
    }

    [Fact]
    public void Too_few_knowledge_points_is_cannot_afford()
    {
        var rig = new CoreRig(Shop);

        var r = rig.Run("purchase", """{"item":{"kind":"monkey_knowledge","id":"BigBloonSabotage"}}""");

        Assert.Equal("rejected_by_game", r.ErrorCode);
        Assert.Equal("cannot_afford", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Equal(9, (double)r.Body["error"]!["details"]!["price"]!);
    }

    [Fact]
    public void A_purchase_from_inside_a_match_is_wrong_screen_suggesting_quit()
    {
        var rig = new CoreRig("""
            { "screen": "in_match", "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false }, "match": {} }
            """);

        var r = rig.Run("purchase", Item);

        Assert.Equal("wrong_screen", r.ErrorCode);
        Assert.Equal("quit", (string?)r.Body["error"]!["details"]!["suggest"]);
    }

    private const string Defeat = """
        { "screen": "defeat", "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false },
          "match": { "cash": 300, "lives": 0, "gameRound": 30 }, "profile": { "monkeyMoney": 120 }, "defeatContinuePrice": 50, "defeatContinueLives": 40 }
        """;

    [Fact]
    public void Defeat_continue_quotes_first_then_continues_with_the_quote()
    {
        var rig = new CoreRig(Defeat);

        var quote = rig.Run("defeat_continue");
        Assert.Equal("confirmation_required", quote.ErrorCode);
        Assert.Equal(50, (double)quote.Body["error"]!["details"]!["quote"]!["price"]!);
        Assert.Equal("MonkeyMoney", (string?)quote.Body["error"]!["details"]!["quote"]!["currency"]);
        Assert.Empty(rig.World.Pressed);

        var r = rig.Run("defeat_continue", confirm: true, quoteId: "q1");
        Assert.True(r.Ok, r.Raw);
        Assert.Equal(50, (double)r.Result!["spent"]!);
        Assert.Equal(40, (int)r.Result["lives"]!);
        Assert.Equal(70, rig.World.MonkeyMoney);
    }

    private const string Powers = """
        {
          "screen": "in_match", "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false },
          "match": { "cash": 650 },
          "towerTypes": [ { "id": "DartMonkey", "name": "Dart Monkey", "cost": 200 } ],
          "powers": [ { "id": "CashDrop", "name": "Cash Drop", "count": 2 }, { "id": "MonkeyBoost", "name": "Monkey Boost", "count": 0 } ],
          "instas": [ { "type": "DartMonkey", "tiers": "2-0-0", "count": 1 } ],
          "track": [ { "x1": -200, "y1": -10, "x2": 200, "y2": 10 } ]
        }
        """;

    [Fact]
    public void Use_power_primes_then_commits_and_consumes_exactly_one()
    {
        var rig = new CoreRig(Powers);

        var r = rig.Run("use_power", """{"power":"cash drop","at":{"x":0,"y":50}}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(1, (int)r.Result!["remaining"]!);
        Assert.Equal(new[] { "Prime", "Commit" }, rig.World.Actuated.Select(p => p.GetType().Name));
    }

    [Fact]
    public void Use_power_with_none_owned_is_none_owned_and_primes_nothing()
    {
        var rig = new CoreRig(Powers);

        var r = rig.Run("use_power", """{"power":"Monkey Boost"}""");

        Assert.Equal("none_owned", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void A_commit_the_game_accepts_without_consuming_anything_is_reported_not_hidden()
    {
        var rig = new CoreRig(Powers.Replace("\"track\"", "\"scripts\": [{\"primitive\": \"Commit\", \"acceptOnly\": true}], \"track\""));

        var r = rig.Run("use_power", """{"power":"CashDrop","at":{"x":0,"y":50}}""");

        Assert.Equal("rejected_by_game", r.ErrorCode);
        Assert.Equal(2, (int)r.Body["error"]!["details"]!["ownedBefore"]!);
        Assert.Equal(2, (int)r.Body["error"]!["details"]!["ownedAfter"]!);
    }

    [Fact]
    public void Place_insta_on_the_track_uses_nothing_and_cancels_the_prime()
    {
        var rig = new CoreRig(Powers);

        var r = rig.Run("place_insta", """{"towerType":"DartMonkey","tiers":"2-0-0","at":{"x":0,"y":0}}""");

        Assert.Equal("invalid_placement", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Equal(new[] { "Prime", "Commit", "CancelPrime" }, rig.World.Actuated.Select(p => p.GetType().Name));
        var inv = rig.Observe("inventory").Body["data"]!["inventory"]!["instaMonkeys"]![0]!;
        Assert.Equal(1, (int)inv["count"]!);
    }

    [Fact]
    public void Place_insta_places_the_tower_at_its_tiers()
    {
        var rig = new CoreRig(Powers);

        var r = rig.Run("place_insta", """{"towerType":"dart","tiers":"2-0-0","at":{"x":-40,"y":40}}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(0, (int)r.Result!["remaining"]!);
        Assert.Equal("2-0-0", (string?)r.Body["board"]!["towers"]![0]!["tiers"]);
        Assert.Equal(650, (double)r.Body["board"]!["cash"]!);
    }

    [Fact]
    public void Hero_panel_shop_items_prime_then_commit_and_buttons_press_directly()
    {
        var rig = new CoreRig("""
            {
              "screen": "in_match", "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false },
              "match": { "cash": 650 },
              "towerTypes": [ { "id": "Geraldo", "name": "Geraldo", "kind": "hero", "cost": 600 } ],
              "towers": [ { "id": 3, "type": "Geraldo", "at": { "x": 30, "y": 30 } } ],
              "hero": { "type": "Geraldo", "towerId": 3, "level": 4,
                        "panel": [ { "id": "shop:ShootyTurret", "kind": "shop_item", "label": "Shooty Turret", "available": true, "price": 120 },
                                   { "id": "Stance", "kind": "button", "label": "Stance", "available": true } ] }
            }
            """);

        var shop = rig.Run("hero_panel", """{"control":"shooty turret","at":{"x":50,"y":50}}""");
        Assert.True(shop.Ok, shop.Raw);
        Assert.Equal(530, (double)shop.Body["board"]!["cash"]!);

        var button = rig.Run("hero_panel", """{"control":"Stance"}""");
        Assert.True(button.Ok, button.Raw);
        Assert.Equal(new[] { "Prime", "Commit", "PanelControl" }, rig.World.Actuated.Select(p => p.GetType().Name));
    }

    [Fact]
    public void A_Geraldo_shop_item_on_a_build_that_cannot_prime_it_is_unsupported_with_the_probe_reason()
    {
        var rig = new CoreRig(Geraldo, degraded: new() { ["prim.Prime.shop_item"] = "InputManager.PrimeTowerShopItem not found" });

        var r = rig.Run("hero_panel", """{"control":"Shooty Turret","at":{"x":50,"y":50}}""");

        Assert.Equal("unsupported", r.ErrorCode);
        Assert.Equal("prim.Prime.shop_item", (string?)r.Body["error"]!["details"]!["capability"]);
        Assert.Equal("InputManager.PrimeTowerShopItem not found", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Empty(rig.World.Actuated);
    }

    private const string Geraldo = """
        {
          "screen": "in_match", "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false },
          "match": { "cash": 650 },
          "towerTypes": [ { "id": "Geraldo", "name": "Geraldo", "kind": "hero", "cost": 600 } ],
          "towers": [ { "id": 3, "type": "Geraldo", "at": { "x": 30, "y": 30 } } ],
          "hero": { "type": "Geraldo", "towerId": 3, "level": 4,
                    "panel": [ { "id": "shop:ShootyTurret", "kind": "shop_item", "label": "Shooty Turret", "available": true, "price": 120 } ] }
        }
        """;

    [Fact]
    public void A_Geraldo_shop_item_is_primed_by_its_bare_item_name_not_its_panel_control_id()
    {
        var rig = new CoreRig("""
            {
              "screen": "in_match", "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false },
              "match": { "cash": 650 },
              "towerTypes": [ { "id": "Geraldo", "name": "Geraldo", "kind": "hero", "cost": 600 } ],
              "towers": [ { "id": 3, "type": "Geraldo", "at": { "x": 30, "y": 30 } } ],
              "hero": { "type": "Geraldo", "towerId": 3, "level": 4,
                        "panel": [ { "id": "shop:ShootyTurret", "kind": "shop_item", "label": "Shooty Turret", "available": true, "price": 120 } ] }
            }
            """);

        var r = rig.Run("hero_panel", """{"control":"shop:ShootyTurret","at":{"x":50,"y":50}}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("shop:ShootyTurret", (string?)r.Result!["control"]);
        Assert.Equal("ShootyTurret", rig.World.Actuated.OfType<Primitive.Prime>().Single().Item);
        Assert.Equal(530, (double)r.Body["board"]!["cash"]!);
    }
}
