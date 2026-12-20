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
                               "startCooldownFraction": 0.3333333333333333, "bannedTargetTypes": ["Sentry"] } ] },
            { "id": "Druid", "name": "Druid", "cost": 400 },
            { "id": "Sentry", "name": "Sentry", "cost": 0 },
            { "id": "BoomerangMonkey", "name": "Boomerang Monkey", "cost": 315 },
            { "id": "MortarMonkey", "name": "Mortar Monkey", "cost": 600,
              "abilities": [ { "id": "Bombardment", "name": "Artillery Bombardment", "cooldownSec": 2 } ] },
            { "id": "SuperMonkey", "name": "Super Monkey", "cost": 2500,
              "abilities": [ { "id": "Darkshift", "name": "Darkshift", "cooldownSec": 10, "target": "position" } ] },
            { "id": "DartlingGunner", "name": "Dartling Gunner", "cost": 850,
              "abilities": [ { "id": "Redeploy", "name": "Redeploy", "cooldownSec": 10, "target": "tower_then_position" } ] }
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

    [Fact]
    public void Overclock_on_its_own_engineer_is_accepted_and_reports_the_engineer()
    {
        // FakeWorld's belief, not yet confirmed live: outside Paragon mode nothing compares the
        // target with the owner (research 09 §4, a static read), and the wiki says an Engineer
        // "can Overclock itself" (research 09b §1). The 'targets' live walkthrough checks it.
        var rig = Rig();

        var r = rig.Run("use_ability", """{"tower":1,"onTower":1}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(1, (int)r.Result!["onTower"]!);
    }

    [Fact]
    public void Overclock_at_the_druids_position_is_the_click_on_the_druid()
    {
        // The live failure case (58.2): Claude passed the Druid's position.
        var rig = Rig();

        var r = rig.Run("use_ability", """{"tower":1,"at":{"x":40,"y":20}}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(2, (int)r.Result!["onTower"]!);
        Assert.Equal(new[] { "PrimeAbility", "Commit" }, rig.World.Actuated.Select(p => p.GetType().Name));
    }

    [Fact]
    public void Overclock_with_no_target_is_refused_with_the_valid_towers_and_nothing_pressed()
    {
        var rig = Rig();

        var r = rig.Run("use_ability", """{"tower":1}""");

        Assert.Equal("rejected_by_game", r.ErrorCode);
        Assert.Contains("needs a Tower: pass onTower (valid: #1, #2, #5, #6, #7)", (string?)r.Body["error"]!["message"]);
        Assert.Equal("[1,2,5,6,7]", r.Body["error"]!["details"]!["validTargets"]!.ToJsonString());
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void Overclock_on_a_banned_tower_is_invalid_target_and_the_mode_is_cancelled()
    {
        var rig = Rig();

        var r = rig.Run("use_ability", """{"tower":1,"onTower":3}""");

        Assert.Equal("invalid_target", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Contains("The game refused Overclock on Tower #3", (string?)r.Body["error"]!["message"]);
        Assert.Equal("[1,2,5,6,7]", r.Body["error"]!["details"]!["validTargets"]!.ToJsonString());
        Assert.Equal(1, (int)r.Body["error"]!["details"]!["tower"]!);
        Assert.Equal(new[] { "PrimeAbility", "Commit", "CancelPrime" }, rig.World.Actuated.Select(p => p.GetType().Name));
        Assert.True((bool)Ability(rig, 1)["ready"]!);
        Assert.DoesNotContain(rig.Journal.Since(0), e => e.Kind == "ability_cast");
    }

    [Fact]
    public void Overclock_on_empty_grass_is_invalid_target_and_the_ability_stays_ready()
    {
        var rig = Rig();

        var r = rig.Run("use_ability", """{"tower":1,"at":{"x":0,"y":-100}}""");

        Assert.Equal("invalid_target", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Contains("The game refused Overclock at (0, -100)", (string?)r.Body["error"]!["message"]);
        Assert.Equal("CancelPrime", rig.World.Actuated.Last().GetType().Name);
        Assert.True((bool)Ability(rig, 1)["ready"]!);
        Assert.True(rig.Run("place_tower", """{"towerType":"Druid","at":{"x":0,"y":-100}}""").Ok);
    }

    [Theory]
    [InlineData("""{"tower":5,"onTower":2}""")]
    [InlineData("""{"tower":5,"at":{"x":0,"y":0}}""")]
    public void An_untargeted_ability_given_a_target_is_refused_with_nothing_pressed(string args)
    {
        var rig = Rig();

        var r = rig.Run("use_ability", args);

        Assert.Equal("rejected_by_game", r.ErrorCode);
        Assert.Contains("Artillery Bombardment takes no target.", (string?)r.Body["error"]!["message"]);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void An_untargeted_ability_still_only_presses_activate_ability()
    {
        var rig = Rig();

        Assert.True(rig.Run("use_ability", """{"tower":5}""").Ok);
        Assert.Equal(new[] { "ActivateAbility" }, rig.World.Actuated.Select(p => p.GetType().Name));
    }

    [Fact]
    public void A_position_target_is_unsupported_until_a_live_run_proves_it()
    {
        var rig = Rig();

        var r = rig.Run("use_ability", """{"tower":6,"at":{"x":0,"y":-100}}""");

        Assert.Equal("unsupported", r.ErrorCode);
        Assert.Equal("prim.PrimeAbility.RepositionTowerInput", (string?)r.Body["error"]!["details"]!["capability"]);
        Assert.Contains("has not run live", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Empty(rig.World.Actuated);
    }

    private static CoreRig PositionOn()
    {
        var spec = WorldSpec.Parse(World);
        spec.Enabled.Add("prim.PrimeAbility.RepositionTowerInput");
        return new CoreRig(spec);
    }

    [Fact]
    public void A_position_target_once_enabled_is_pressed_then_clicked_at_the_spot()
    {
        var rig = PositionOn();

        var r = rig.Run("use_ability", """{"tower":6,"at":{"x":0,"y":-100}}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("""{"x":0,"y":-100}""", r.Result!["at"]!.ToJsonString());
        Assert.Collection(rig.World.Actuated,
            p => Assert.Equal(new Primitive.PrimeAbility(6, "Darkshift", AbilityTargets.Position), p),
            p => Assert.Equal(new Primitive.Commit(new WorldPosition(0, -100)), p));
    }

    [Theory]
    [InlineData("""{"tower":6,"onTower":2}""")]
    [InlineData("""{"tower":6}""")]
    public void A_position_target_needs_at_and_not_a_tower(string args)
    {
        var rig = PositionOn();

        var r = rig.Run("use_ability", args);

        Assert.Equal("rejected_by_game", r.ErrorCode);
        Assert.Contains("Darkshift needs a position: pass at.", (string?)r.Body["error"]!["message"]);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void A_tower_then_position_target_is_unsupported_until_a_live_run_proves_it()
    {
        var rig = Rig();

        var r = rig.Run("use_ability", """{"tower":7,"onTower":2,"at":{"x":0,"y":-100}}""");

        Assert.Equal("unsupported", r.ErrorCode);
        Assert.Equal("prim.PrimeAbility.RedeployInput", (string?)r.Body["error"]!["details"]!["capability"]);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void Degrading_tower_targets_leaves_untargeted_abilities_working()
    {
        var rig = new CoreRig(World, new() { ["prim.PrimeAbility.OverclockInput"] = "AbilityButton.CheckAndActivateAbility not found" });

        var overclock = rig.Run("use_ability", """{"tower":1,"onTower":2}""");

        Assert.Equal("unsupported", overclock.ErrorCode);
        Assert.Equal("prim.PrimeAbility.OverclockInput", (string?)overclock.Body["error"]!["details"]!["capability"]);
        // Broken by the game build, not waiting on a live run: the caller should report it.
        Assert.Null(overclock.Body["error"]!["details"]!["unproven"]);
        Assert.True(rig.Run("use_ability", """{"tower":5}""").Ok);
    }

    [Fact]
    public void Degrading_untargeted_abilities_leaves_overclock_working()
    {
        var rig = new CoreRig(World, new() { ["prim.ActivateAbility"] = "ActivateAbility not found" });

        Assert.True(rig.Run("use_ability", """{"tower":1,"onTower":2}""").Ok);
        Assert.Equal("unsupported", rig.Run("use_ability", """{"tower":5}""").ErrorCode);
    }

    [Fact]
    public void A_freshly_bought_overclock_cools_down_only_while_a_round_runs()
    {
        // Live, 58.2: a just-bought Overclock answered "cooling down (14.9 s)", and the cooldown did
        // not tick between Rounds, so the target checks never ran until a Round was started.
        var rig = Rig();
        var placed = rig.Run("place_tower", """{"towerType":"Engineer Monkey","at":{"x":-100,"y":20}}""");
        Assert.True(placed.Ok, placed.Raw);
        var eng = (int)placed.Result!["towerId"]!;

        Assert.False((bool)Ability(rig, eng)["ready"]!);
        Assert.Equal(15, (double)Ability(rig, eng)["cooldownRemainingSec"]!);
        rig.Step(60 * 60);
        var between = rig.Run("use_ability", $$"""{"tower":{{eng}},"onTower":2}""");
        Assert.Equal("not_ready", (string?)between.Body["error"]!["details"]!["reason"]);

        Assert.True(rig.Run("start_round", "{}").Ok);
        rig.Step(15 * 60 + 1);
        Assert.True(rig.Run("use_ability", $$"""{"tower":{{eng}},"onTower":2}""").Ok);
    }

    [Fact]
    public void An_ability_with_no_observed_start_cooldown_is_ready_as_soon_as_it_is_bought()
    {
        // Only Overclock was seen starting on a cooldown (58.2), and AbilityModel.startOffCooldown
        // makes it per model, so FakeWorld assumes no start cooldown unless a spec names one.
        var rig = Rig();
        var placed = rig.Run("place_tower", """{"towerType":"Mortar Monkey","at":{"x":-100,"y":20}}""");
        Assert.True(placed.Ok, placed.Raw);

        Assert.True((bool)Ability(rig, (int)placed.Result!["towerId"]!)["ready"]!);
    }

    [Fact]
    public void A_cooldown_does_not_tick_while_a_popup_pauses_the_round()
    {
        // Inferred, not observed live: the Profile level-up overlay pauses the Match behind it,
        // so the Round does not advance and neither does a cooldown.
        var rig = new CoreRig("""
            {
              "screen": "in_match",
              "mode": { "map": "Tutorial", "difficulty": "Medium", "mode": "Deflation", "flaggable": false },
              "match": { "cash": 650, "gameRound": 5, "roundFrames": 20, "autoStart": true, "profileLevelUpAfterRound": 6 },
              "towerTypes": [
                { "id": "EngineerMonkey", "name": "Engineer Monkey", "cost": 350,
                  "abilities": [ { "id": "AbilityModel_Overclock", "name": "Overclock", "cooldownSec": 45, "target": "tower",
                                   "startCooldownFraction": 0.3333333333333333 } ] }
              ]
            }
            """);
        var placed = rig.Run("place_tower", """{"towerType":"Engineer Monkey","at":{"x":-100,"y":20}}""");
        Assert.True(placed.Ok, placed.Raw);
        var eng = (int)placed.Result!["towerId"]!;
        Assert.True(rig.Run("start_round", "{}").Ok);
        rig.Step(40);
        Assert.Equal("Level Up", (string?)rig.Observe("screen").Body["screen"]!["popup"]!["title"]);
        var before = (double)Ability(rig, eng)["cooldownRemainingSec"]!;

        rig.Step(60 * 5);

        Assert.Equal(before, (double)Ability(rig, eng)["cooldownRemainingSec"]!);
    }

    [Fact]
    public void Overclock_cooling_down_is_not_ready_with_nothing_pressed()
    {
        var rig = Rig();
        Assert.True(rig.Run("use_ability", """{"tower":1,"onTower":2}""").Ok);
        rig.World.Actuated.Clear();

        var again = rig.Run("use_ability", """{"tower":1,"onTower":2}""");

        Assert.Equal("not_ready", (string?)again.Body["error"]!["details"]!["reason"]);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void Overclock_given_both_a_tower_and_a_position_is_refused_and_presses_nothing()
    {
        var rig = Rig();

        var r = rig.Run("use_ability", """{"tower":1,"onTower":2,"at":{"x":0,"y":-100}}""");

        Assert.Equal("rejected_by_game", r.ErrorCode);
        Assert.Equal("mod", (string?)r.Body["error"]!["details"]!["refusedBy"]);
        Assert.Contains("Overclock takes one Tower: pass onTower or at, not both.", r.Raw);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void Overclock_onto_a_tower_that_does_not_exist_is_invalid_target_with_nothing_pressed()
    {
        var rig = Rig();

        var r = rig.Run("use_ability", """{"tower":1,"onTower":999}""");

        Assert.Equal("invalid_target", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Contains("There is no Tower #999", (string?)r.Body["error"]!["message"]);
        Assert.Equal("[1,2,5,6,7]", r.Body["error"]!["details"]!["validTargets"]!.ToJsonString());
        Assert.Empty(rig.World.Actuated);
    }

    [Theory]
    [InlineData("""{"tower":1}""")]
    [InlineData("""{"tower":5,"onTower":2}""")]
    [InlineData("""{"tower":1,"onTower":999}""")]
    public void A_target_refused_before_anything_is_pressed_says_the_mod_refused_it(string args)
    {
        var r = Rig().Run("use_ability", args);

        Assert.Equal("mod", (string?)r.Body["error"]!["details"]!["refusedBy"]);
    }

    [Fact]
    public void A_target_the_game_refused_is_not_marked_as_refused_by_the_mod()
    {
        var r = Rig().Run("use_ability", """{"tower":1,"onTower":3}""");

        Assert.Null(r.Body["error"]!["details"]!["refusedBy"]);
    }

    [Fact]
    public void Overclock_reports_the_tower_the_game_says_it_buffed_not_the_one_asked_for()
    {
        // FakeWorld's click selects the nearest Tower within its radius: a click near the Druid
        // reports the Druid even when the caller named it only by position.
        var rig = Rig();

        var r = rig.Run("use_ability", """{"tower":1,"at":{"x":43,"y":22}}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(2, (int)r.Result!["onTower"]!);
        Assert.Equal("""{"x":43,"y":22}""", r.Result["at"]!.ToJsonString());
    }

    [Fact]
    public void In_a_flaggable_mode_overclock_presses_nothing()
    {
        var rig = new CoreRig(World.Replace("\"flaggable\": false", "\"flaggable\": true"));

        var r = rig.Run("use_ability", """{"tower":1,"onTower":2}""");

        Assert.Equal("refused_flaggable_mode", r.ErrorCode);
        Assert.Empty(rig.World.ActuatedActions);
    }

    [Fact]
    public void Blood_sacrifice_stays_switched_off_though_overclock_is_proven()
    {
        // The same click on a Tower as Overclock, but its own input class, which has not run live.
        var rig = new CoreRig("""
            {
              "screen": "in_match",
              "mode": { "map": "Tutorial", "difficulty": "Medium", "mode": "Sandbox", "flaggable": false },
              "match": { "cash": 650 },
              "towerTypes": [
                { "id": "SuperMonkey", "name": "Super Monkey", "cost": 2500,
                  "abilities": [ { "id": "BloodSacrifice", "name": "Blood Sacrifice", "cooldownSec": 30, "inputMode": "BloodSacrificeInput" } ] },
                { "id": "DartMonkey", "name": "Dart Monkey", "cost": 200 } ],
              "towers": [ { "id": 1, "type": "SuperMonkey", "tiers": "0-0-0", "at": { "x": 0, "y": 40 } },
                          { "id": 2, "type": "DartMonkey", "at": { "x": 40, "y": 40 } } ]
            }
            """);

        var r = rig.Run("use_ability", """{"tower":1,"onTower":2}""");

        Assert.Equal("unsupported", r.ErrorCode);
        Assert.Equal("prim.PrimeAbility.BloodSacrificeInput", (string?)r.Body["error"]!["details"]!["capability"]);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void Overclock_whose_target_the_game_did_not_read_back_says_so_and_names_no_tower()
    {
        // GameWorld reads the buffed Tower from Ability.createdBehaviors; when that read fails the
        // receipt names none, and the result says the target is not confirmed.
        var rig = new CoreRig(World.Replace("\"bannedTargetTypes\": [\"Sentry\"]", "\"bannedTargetTypes\": [\"Sentry\"], \"readBack\": false"));

        var r = rig.Run("use_ability", """{"tower":1,"onTower":2}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Null(r.Result!["onTower"]);
        Assert.False((bool)r.Result["readBack"]!);
    }
}
