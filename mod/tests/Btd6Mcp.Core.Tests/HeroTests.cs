using System.Linq;
using Btd6Mcp.Testing;

namespace Btd6Mcp.Core.Tests;

/// <summary>
/// Seam 1: what a Hero looks like through the port. The game holds a Geraldo shop stock for
/// every player whatever the Hero (found live in 58.2, Quincy level 16), so FakeWorld does too.
/// </summary>
public class HeroTests
{
    // Hand-made fixture: prices and names are illustrative.
    private const string QuincyAt16 = """
        {
          "screen": "in_match",
          "mode": { "map": "Tutorial", "difficulty": "Hard", "mode": "CHIMPS", "flaggable": false },
          "match": { "cash": 7000, "roundFrames": 100000 },
          "towerTypes": [ { "id": "DartMonkey", "name": "Dart Monkey", "cost": 255, "upgrades": [[140, 220, 300, 1800, 15000], [115, 190, 400, 7000, 45500], [85, 230, 520, 2500, 32000]] },
                          { "id": "Quincy", "name": "Quincy", "kind": "hero", "cost": 540,
                            "abilities": [ { "id": "AbilityModel_StormOfArrowsAbility", "name": "Storm of Arrows", "cooldownSec": 60 } ] } ],
          "towers": [ { "id": 7, "type": "DartMonkey", "at": { "x": -40, "y": 60 } }, { "id": 5882, "type": "Quincy", "at": { "x": 0, "y": 60 } } ],
          "hero": { "type": "Quincy", "towerId": 5882, "level": 16, "levelUpPrice": 6590 },
          "geraldoShop": [ { "id": "shop:ShootyTurret", "kind": "shop_item", "label": "Shooty Turret", "available": true, "price": 270 } ]
        }
        """;

    [Fact]
    public void A_hero_other_than_geraldo_has_level_up_and_no_shop_items_in_its_hero_panel()
    {
        var rig = new CoreRig(QuincyAt16);

        var reply = rig.Observe("hero");

        Assert.True(reply.Ok, reply.Raw);
        var panel = reply.Body["data"]!["hero"]!["panel"]!.AsArray();
        Assert.Equal(new[] { "level_up" }, panel.Select(c => (string?)c!["id"]));
        Assert.Equal(6590, (double)panel[0]!["price"]!);
    }

    [Fact]
    public void Geraldo_lists_the_shop_stock_after_level_up()
    {
        var rig = new CoreRig(QuincyAt16.Replace("\"Quincy\"", "\"Geraldo\""));

        var panel = rig.Observe("hero").Body["data"]!["hero"]!["panel"]!.AsArray();

        Assert.Equal(new[] { "level_up", "shop:ShootyTurret" }, panel.Select(c => (string?)c!["id"]));
    }

    [Fact]
    public void Level_up_on_the_hero_panel_buys_the_next_hero_level_with_cash()
    {
        var rig = new CoreRig(QuincyAt16);

        var r = rig.Run("hero_panel", """{"control":"level up"}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(410, (double)r.Body["board"]!["cash"]!);
        Assert.Equal(17, (int)r.Body["board"]!["hero"]!["level"]!);
    }

    [Fact]
    public void A_hero_on_the_board_has_a_hero_level_and_no_tiers_or_upgrade_prices()
    {
        var rig = new CoreRig(QuincyAt16);

        var tower = rig.Observe("board").Body["board"]!["towers"]![1]!;

        Assert.Equal("0-0-0", (string?)tower["tiers"]);
        Assert.Equal(16, (int)tower["level"]!);
        Assert.Equal("[null,null,null]", tower["next"]!.ToJsonString());
    }

    [Fact]
    public void A_hero_in_the_tower_lens_has_a_hero_level_and_no_upgrade_paths()
    {
        var rig = new CoreRig(QuincyAt16);

        var tower = rig.Send("observe", """{"lenses":["tower"],"args":{"tower":5882}}""").Body["data"]!["tower"]!;

        Assert.Equal("0-0-0", (string?)tower["tiers"]);
        Assert.Equal(16, (int)tower["level"]!);
        Assert.Empty(tower["paths"]!.AsArray());
    }

    [Fact]
    public void A_tower_that_is_not_the_hero_has_no_level()
    {
        var rig = new CoreRig(QuincyAt16);

        var tower = rig.Observe("board").Body["board"]!["towers"]![0]!;

        Assert.Null(tower["level"]);
    }

    [Fact]
    public void Use_ability_names_the_ability_as_get_tower_does()
    {
        var rig = new CoreRig(QuincyAt16);

        var r = rig.Run("use_ability", """{"tower":5882,"ability":"storm"}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("AbilityModel_StormOfArrowsAbility", (string?)r.Result!["ability"]);
        Assert.Equal("Storm of Arrows", (string?)r.Result["name"]);
    }
}
