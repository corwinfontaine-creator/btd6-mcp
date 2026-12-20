using System.Linq;
using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Testing;

namespace Btd6Mcp.Core.Tests;

/// <summary>
/// Seam 1: Abilities that need an Ability Target (Overclock takes a Tower). The press opens the
/// game's targeting input mode; the player's click on a Tower or a spot commits it, and the game
/// decides which targets are valid.
/// </summary>
public class AbilityTargetTests
{
    // Hand-made fixture: names, prices and cooldowns are illustrative, not game data (ADR 0006).
    // #1 Engineer with Overclock (an Ability Target: a Tower), #2 Druid, #3 a Sentry (a banned
    // Tower Type), #4 a Paragon, #5 a Mortar with an untargeted Ability, #6 a Super Monkey whose
    // Darkshift takes a position, #7 a Dartling whose Redeploy takes a Tower then a position.
    private const string World = """
        {
          "screen": "in_match",
          "mode": { "map": "Tutorial", "difficulty": "Medium", "mode": "Deflation", "flaggable": false },
          "match": { "cash": 650, "roundFrames": 100000 },
          "towerTypes": [
            { "id": "EngineerMonkey", "name": "Engineer Monkey", "cost": 350,
              "abilities": [ { "id": "AbilityModel_Overclock", "name": "Overclock", "cooldownSec": 45, "target": "tower",
                               "bannedTargetTypes": ["Sentry"] } ] },
            { "id": "Druid", "name": "Druid", "cost": 400 },
            { "id": "Sentry", "name": "Sentry", "cost": 0 },
            { "id": "BoomerangMonkey", "name": "Boomerang Monkey", "cost": 315 },
            { "id": "MortarMonkey", "name": "Mortar Monkey", "cost": 600,
              "abilities": [ { "id": "Bombardment", "name": "Artillery Bombardment", "cooldownSec": 2 } ] },
            { "id": "SuperMonkey", "name": "Super Monkey", "cost": 2500,
              "abilities": [ { "id": "Darkshift", "name": "Darkshift", "cooldownSec": 10, "target": "position" } ] },
            { "id": "DartlingGunner", "name": "Dartling Gunner", "cost": 850,
              "abilities": [ { "id": "Redeploy", "name": "Redeploy", "cooldownSec": 10, "target": "other" } ] }
          ],
          "towers": [
            { "id": 1, "type": "EngineerMonkey", "tiers": "0-4-0", "at": { "x": -40, "y": 20 } },
            { "id": 2, "type": "Druid", "at": { "x": 40, "y": 20 } },
            { "id": 3, "type": "Sentry", "at": { "x": -40, "y": 60 } },
            { "id": 4, "type": "BoomerangMonkey", "tiers": "5-0-0", "paragonDegree": 1, "at": { "x": 40, "y": 60 } },
            { "id": 5, "type": "MortarMonkey", "at": { "x": 0, "y": 90 } },
            { "id": 6, "type": "SuperMonkey", "at": { "x": 100, "y": -60 } },
            { "id": 7, "type": "DartlingGunner", "at": { "x": -100, "y": -60 } }
          ]
        }
        """;

    private static CoreRig Rig() => new(World);

    private static JsonNode Ability(CoreRig rig, int tower) =>
        rig.Send("observe", "{\"lenses\":[\"tower\"],\"args\":{\"tower\":" + tower + "}}").Body["data"]!["tower"]!["abilities"]![0]!;

    [Fact]
    public void Get_tower_reports_that_overclock_needs_a_tower_and_which_towers_are_valid()
    {
        var a = Ability(Rig(), 1);

        Assert.Equal("tower", (string?)a["target"]);
        Assert.Equal("OverclockInput", (string?)a["inputMode"]);
        var valid = a["validTargets"]!.AsArray().Select(v => (int)v!).ToList();
        Assert.Contains(2, valid);
        Assert.Contains(1, valid);
        Assert.DoesNotContain(3, valid);
        Assert.DoesNotContain(4, valid);
    }

    [Fact]
    public void Overclock_on_a_tower_presses_the_ability_then_clicks_the_tower()
    {
        var rig = Rig();

        var r = rig.Run("use_ability", """{"tower":1,"onTower":2}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(2, (int)r.Result!["onTower"]!);
        Assert.Equal("Overclock", (string?)r.Result["name"]);
        Assert.Collection(rig.World.Actuated,
            p => Assert.Equal(new Primitive.PrimeAbility(1, "AbilityModel_Overclock", AbilityTargets.Tower), p),
            p => Assert.Equal(2, Assert.IsType<Primitive.Commit>(p).OnTower));
        Assert.False((bool)Ability(rig, 1)["ready"]!);
        var cast = Assert.Single(rig.Journal.Since(0), e => e.Kind == "ability_cast");
        Assert.Equal(2, (int)cast.Data!["target"]!);
    }
}
