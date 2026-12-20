using System.Linq;
using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Testing;

namespace Btd6Mcp.Core.Tests;

/// <summary>
/// Seam 1: the Ability Targets beyond a Tower clicked on release (research 09): a position through
/// the game's Placement Ghost (Darkshift, Mega Mine), a Tower picked on the press (Door Gunner), a
/// Tower then a position (Redeploy), and the inputs use_ability cannot drive (Ambush Tech, Carpet
/// Bomb's points). Built ones stay off until a live run proves them, so most tests turn them on.
/// </summary>
public class AbilityTargetKindsTests
{
    // Hand-made fixture: names, prices and cooldowns are illustrative, not game data (ADR 0006).
    // The track is the band y in [-10, 10].
    // #1 Super Monkey (Dark Knight): Darkshift within its range 53, through RepositionTowerInput.
    // #2 Brickell stand-in: Mega Mine anywhere placeable, through DeployInput.
    // #3 Heli Pilot: Redeploy (RedeployInput; Helis and Aces banned) and Door Gunner
    //    (DoorGunnerInput; not itself, Tier 4 and below).
    // #4 Dart Monkey, #5 a 5-0-0 Dart Monkey, #6 a Monkey Ace whose Carpet Bomb takes no aim,
    // #7 an Engineer whose Ambush Tech input the Ability's button does not open.
    private const string World = """
        {
          "screen": "in_match",
          "mode": { "map": "Tutorial", "difficulty": "Medium", "mode": "Sandbox", "flaggable": false },
          "match": { "cash": 650, "roundFrames": 100000 },
          "track": [ { "x1": -200, "y1": -10, "x2": 200, "y2": 10 } ],
          "towerTypes": [
            { "id": "SuperMonkey", "name": "Super Monkey", "cost": 2500,
              "abilities": [ { "id": "DarkKnightDarkshift", "name": "Darkshift", "cooldownSec": 20, "inputMode": "RepositionTowerInput", "rangeLimit": 53 } ] },
            { "id": "AdmiralBrickell", "name": "Admiral Brickell", "cost": 750,
              "abilities": [ { "id": "MegaMine", "name": "Mega Mine", "cooldownSec": 60, "inputMode": "DeployInput" } ] },
            { "id": "HeliPilot", "name": "Heli Pilot", "cost": 1600,
              "abilities": [
                { "id": "Redeploy", "name": "Redeploy", "cooldownSec": 45, "inputMode": "RedeployInput", "bannedTargetTypes": ["HeliPilot", "MonkeyAce"] },
                { "id": "DoorGunner", "name": "Door Gunner", "cooldownSec": 60, "inputMode": "DoorGunnerInput", "excludesOwner": true, "maxTargetTier": 4 } ] },
            { "id": "DartMonkey", "name": "Dart Monkey", "cost": 200 },
            { "id": "MonkeyAce", "name": "Monkey Ace", "cost": 800,
              "abilities": [ { "id": "CarpetBomb", "name": "Carpet Bomb", "cooldownSec": 60 } ] },
            { "id": "EngineerMonkey", "name": "Engineer Monkey", "cost": 350,
              "abilities": [ { "id": "AmbushTech", "name": "Ambush Tech", "cooldownSec": 5, "inputMode": "AmbushTechInput" } ] }
          ],
          "towers": [
            { "id": 1, "type": "SuperMonkey", "tiers": "0-0-3", "at": { "x": 0, "y": 40 } },
            { "id": 2, "type": "AdmiralBrickell", "at": { "x": -100, "y": 60 } },
            { "id": 3, "type": "HeliPilot", "tiers": "0-5-0", "at": { "x": 100, "y": 60 } },
            { "id": 4, "type": "DartMonkey", "at": { "x": 60, "y": -40 } },
            { "id": 5, "type": "DartMonkey", "tiers": "5-0-0", "at": { "x": -60, "y": -40 } },
            { "id": 6, "type": "MonkeyAce", "at": { "x": -120, "y": -80 } },
            { "id": 7, "type": "EngineerMonkey", "at": { "x": 120, "y": -80 } }
          ]
        }
        """;

    private static CoreRig Rig(params string[] enabled)
    {
        var spec = WorldSpec.Parse(World);
        spec.Enabled.AddRange(enabled);
        return new CoreRig(spec);
    }

    // One capability per input class: a live run proves a class, not every class that shares its gesture.
    private const string Place = "prim.PrimeAbility.RepositionTowerInput";
    private const string MegaMine = "prim.PrimeAbility.DeployInput";
    private const string Redeploy = "prim.PrimeAbility.RedeployInput";
    private const string Press = "prim.PrimeAbility.DoorGunnerInput";

    private static JsonNode Abilities(CoreRig rig, int tower) =>
        rig.Send("observe", "{\"lenses\":[\"tower\"],\"args\":{\"tower\":" + tower + "}}").Body["data"]!["tower"]!;

    private static JsonNode AbilityOf(CoreRig rig, int tower, string id) =>
        Abilities(rig, tower)["abilities"]!.AsArray().First(a => (string?)a!["id"] == id)!;

    private static JsonNode TowerOnBoard(CoreRig rig, int id) =>
        rig.Observe("board").Body["board"]!["towers"]!.AsArray().First(t => (int)t!["id"]! == id)!;

    // ---------------- what get_tower says ----------------

    [Fact]
    public void Get_tower_says_why_each_built_but_unproven_target_is_unsupported()
    {
        var rig = Rig();

        var megaMine = AbilityOf(rig, 2, "MegaMine");
        Assert.Equal("position", (string?)megaMine["target"]);
        Assert.Contains("has not run live", (string?)megaMine["unsupported"]);
        Assert.Contains("Door Gunner", (string?)AbilityOf(rig, 3, "DoorGunner")["unsupported"]);
    }

    [Fact]
    public void Get_tower_shows_nothing_unsupported_for_darkshift_and_redeploy_which_ran_live()
    {
        // Live, 58.2 (research 07): RepositionTowerInput and RedeployInput passed the targets walkthrough.
        var rig = Rig();

        var darkshift = AbilityOf(rig, 1, "DarkKnightDarkshift");
        Assert.Equal("position", (string?)darkshift["target"]);
        Assert.Null(darkshift["unsupported"]);
        var redeploy = AbilityOf(rig, 3, "Redeploy");
        Assert.Equal("tower_then_position", (string?)redeploy["target"]);
        Assert.Null(redeploy["unsupported"]);
    }

    [Fact]
    public void Redeploy_lists_the_towers_it_may_carry_and_door_gunner_leaves_out_its_heli_and_tier_5s()
    {
        var rig = Rig(Redeploy, Press);

        Assert.Equal("[1,2,4,5,7]", AbilityOf(rig, 3, "Redeploy")["validTargets"]!.ToJsonString());
        Assert.Equal("[1,2,4,6,7]", AbilityOf(rig, 3, "DoorGunner")["validTargets"]!.ToJsonString());
    }

    [Fact]
    public void Get_tower_lists_no_valid_targets_for_a_target_that_is_switched_off()
    {
        // GameWorld reads the input's data (GetCustomInputData) only for a target it may use.
        var rig = Rig();

        Assert.Null(AbilityOf(rig, 3, "DoorGunner")["validTargets"]);
    }

    // ---------------- a position through the Placement Ghost ----------------

    [Fact]
    public void Mega_mine_is_unsupported_until_a_live_run_proves_it_and_nothing_is_pressed()
    {
        var rig = Rig();

        var r = rig.Run("use_ability", """{"tower":2,"at":{"x":140,"y":-100}}""");

        Assert.Equal("unsupported", r.ErrorCode);
        Assert.Equal(MegaMine, (string?)r.Body["error"]!["details"]!["capability"]);
        Assert.True((bool)r.Body["error"]!["details"]!["unproven"]!);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void Proving_darkshift_live_does_not_switch_on_mega_mine()
    {
        // Both commit through the Placement Ghost, but each input class has its own checks and read-back.
        var rig = Rig();

        var r = rig.Run("use_ability", """{"tower":2,"at":{"x":140,"y":-100}}""");

        Assert.Equal("unsupported", r.ErrorCode);
        Assert.Equal(MegaMine, (string?)r.Body["error"]!["details"]!["capability"]);
        Assert.Contains("has not run live", (string?)AbilityOf(rig, 2, "MegaMine")["unsupported"]);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void Darkshift_within_its_range_moves_the_super_monkey_and_reads_back_the_spot()
    {
        var rig = Rig(Place);

        var r = rig.Run("use_ability", """{"tower":1,"at":{"x":30,"y":50}}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("""{"x":30,"y":50}""", r.Result!["at"]!.ToJsonString());
        Assert.Null(r.Result["readBack"]);
        Assert.Collection(rig.World.Actuated,
            p => Assert.Equal(new Primitive.PrimeAbility(1, "DarkKnightDarkshift", AbilityTargets.Position), p),
            p => Assert.Equal(new Primitive.Commit(new WorldPosition(30, 50)), p));
        Assert.Equal("""{"x":30,"y":50}""", TowerOnBoard(rig, 1)["at"]!.ToJsonString());
        Assert.False((bool)AbilityOf(rig, 1, "DarkKnightDarkshift")["ready"]!);
    }

    [Theory]
    [InlineData("""{"x":0,"y":0}""", "(0, 0)")] // on the track
    [InlineData("""{"x":100,"y":100}""", "(100, 100)")] // beyond Dark Knight's range of 53
    public void Darkshift_to_a_spot_the_game_would_not_place_at_is_invalid_target_and_stays_ready(string at, string shown)
    {
        var rig = Rig(Place);

        var r = rig.Run("use_ability", "{\"tower\":1,\"at\":" + at + "}");

        Assert.Equal("invalid_target", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Null(r.Body["error"]!["details"]!["refusedBy"]);
        Assert.Contains($"The game refused Darkshift at {shown}.", (string?)r.Body["error"]!["message"]);
        Assert.Equal(new[] { "PrimeAbility", "Commit", "CancelPrime" }, rig.World.Actuated.Select(p => p.GetType().Name));
        Assert.True((bool)AbilityOf(rig, 1, "DarkKnightDarkshift")["ready"]!);
        Assert.Equal("""{"x":0,"y":40}""", TowerOnBoard(rig, 1)["at"]!.ToJsonString());
    }

    [Fact]
    public void Mega_mine_anywhere_placeable_reads_back_the_spot_and_leaves_brickell_where_she_is()
    {
        var rig = Rig(MegaMine);

        var r = rig.Run("use_ability", """{"tower":2,"at":{"x":140,"y":-100}}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("""{"x":140,"y":-100}""", r.Result!["at"]!.ToJsonString());
        Assert.Equal("""{"x":-100,"y":60}""", TowerOnBoard(rig, 2)["at"]!.ToJsonString());
    }

    // ---------------- a Tower picked on the press ----------------

    [Fact]
    public void Door_gunner_picks_up_a_tower_on_the_press_once_enabled()
    {
        var rig = Rig(Press);

        var r = rig.Run("use_ability", """{"tower":3,"ability":"Door Gunner","onTower":4}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(4, (int)r.Result!["onTower"]!);
        Assert.Collection(rig.World.Actuated,
            p => Assert.Equal(new Primitive.PrimeAbility(3, "DoorGunner", AbilityTargets.Tower), p),
            p => Assert.Equal(4, Assert.IsType<Primitive.Commit>(p).OnTower));
    }

    [Theory]
    [InlineData(3)] // its own Heli
    [InlineData(5)] // a Tier 5
    public void Door_gunner_on_a_tower_it_may_not_carry_is_invalid_target(int onTower)
    {
        var rig = Rig(Press);

        var r = rig.Run("use_ability", "{\"tower\":3,\"ability\":\"Door Gunner\",\"onTower\":" + onTower + "}");

        Assert.Equal("invalid_target", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Equal("[1,2,4,6,7]", r.Body["error"]!["details"]!["validTargets"]!.ToJsonString());
        Assert.True((bool)AbilityOf(rig, 3, "DoorGunner")["ready"]!);
    }

    [Fact]
    public void Door_gunner_is_unsupported_until_a_live_run_proves_the_press()
    {
        var rig = Rig();

        var r = rig.Run("use_ability", """{"tower":3,"ability":"Door Gunner","onTower":4}""");

        Assert.Equal("unsupported", r.ErrorCode);
        Assert.Equal(Press, (string?)r.Body["error"]!["details"]!["capability"]);
        Assert.Empty(rig.World.Actuated);
    }

    // ---------------- a Tower then a position ----------------

    [Fact]
    public void Redeploy_carries_the_tower_to_the_spot_and_reads_back_both()
    {
        var rig = Rig(Redeploy);

        var r = rig.Run("use_ability", """{"tower":3,"ability":"Redeploy","onTower":4,"at":{"x":20,"y":-60}}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(4, (int)r.Result!["onTower"]!);
        Assert.Equal("""{"x":20,"y":-60}""", r.Result["at"]!.ToJsonString());
        Assert.Collection(rig.World.Actuated,
            p => Assert.Equal(new Primitive.PrimeAbility(3, "Redeploy", AbilityTargets.TowerThenPosition), p),
            p => Assert.Equal(new Primitive.Commit(new WorldPosition(20, -60), 4), p));
        Assert.Equal("""{"x":20,"y":-60}""", TowerOnBoard(rig, 4)["at"]!.ToJsonString());
    }

    [Theory]
    [InlineData("""{"tower":3,"ability":"Redeploy","onTower":4}""")]
    [InlineData("""{"tower":3,"ability":"Redeploy","at":{"x":20,"y":-60}}""")]
    public void Redeploy_needs_both_a_tower_and_a_spot_and_presses_nothing_without_them(string args)
    {
        var rig = Rig(Redeploy);

        var r = rig.Run("use_ability", args);

        Assert.Equal("mod", (string?)r.Body["error"]!["details"]!["refusedBy"]);
        Assert.Contains("Redeploy needs a Tower then a position: pass onTower (the Tower to move, one of #1, #2, #4, #5, #7) and at (where to put it).",
            (string?)r.Body["error"]!["message"]);
        Assert.Empty(rig.World.Actuated);
    }

    [Theory]
    [InlineData("""{"tower":3,"ability":"Redeploy","onTower":6,"at":{"x":20,"y":-60}}""", "on Tower #6 to (20, -60)")] // an Ace: banned
    [InlineData("""{"tower":3,"ability":"Redeploy","onTower":4,"at":{"x":20,"y":0}}""", "on Tower #4 to (20, 0)")] // onto the track
    public void Redeploy_of_a_banned_tower_or_onto_the_track_is_invalid_target_and_moves_nothing(string args, string aim)
    {
        var rig = Rig(Redeploy);

        var r = rig.Run("use_ability", args);

        Assert.Equal("invalid_target", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Contains($"The game refused Redeploy {aim}.", (string?)r.Body["error"]!["message"]);
        Assert.Equal("CancelPrime", rig.World.Actuated.Last().GetType().Name);
        Assert.True((bool)AbilityOf(rig, 3, "Redeploy")["ready"]!);
        Assert.Equal("""{"x":60,"y":-40}""", TowerOnBoard(rig, 4)["at"]!.ToJsonString());
    }

    [Fact]
    public void Redeploy_and_darkshift_run_without_the_try_unproven_switch()
    {
        // Live, 58.2 (research 07): both passed the targets walkthrough, so neither needs try-unproven.
        var rig = Rig();

        Assert.True(rig.Run("use_ability", """{"tower":3,"ability":"Redeploy","onTower":4,"at":{"x":20,"y":-60}}""").Ok);
        Assert.True(rig.Run("use_ability", """{"tower":1,"at":{"x":30,"y":50}}""").Ok);
    }

    // ---------------- what use_ability cannot drive ----------------

    [Fact]
    public void Ambush_tech_is_unsupported_by_name_with_the_reason()
    {
        var rig = Rig(Place, Redeploy, Press);

        var r = rig.Run("use_ability", """{"tower":7,"at":{"x":0,"y":0}}""");

        Assert.Equal("unsupported", r.ErrorCode);
        Assert.Contains("use_ability cannot use Ambush Tech (AmbushTechInput): Ambush Tech's area is opened by the Tech Bot's own tower-menu button",
            (string?)r.Body["error"]!["message"]);
        Assert.Equal("AmbushTechInput", (string?)r.Body["error"]!["details"]!["inputMode"]);
        Assert.Equal("prim.PrimeAbility.other", (string?)r.Body["error"]!["details"]!["capability"]);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void Carpet_bomb_with_no_input_class_takes_no_aim_and_fires_on_the_press()
    {
        // Research 09 section 3.8 reads CarpetBombAbility.GetCustomInputClass(true) as null: the
        // button fires it along the points set beforehand through the Ace Paragon's Targeting. The
        // fixture declares that belief by giving the Ability no inputMode.
        var rig = Rig();

        Assert.Equal("none", (string?)AbilityOf(rig, 6, "CarpetBomb")["target"]);
        Assert.True(rig.Run("use_ability", """{"tower":6}""").Ok);
        Assert.Equal(new[] { "ActivateAbility" }, rig.World.Actuated.Select(p => p.GetType().Name));
    }

    [Fact]
    public void Carpet_bombs_multi_point_input_is_unsupported_by_name_with_the_reason()
    {
        // Should a game build report ParagonCarpetBombSelectMultiPoint as the Ability's own input
        // class, the AbilityInputs map names why use_ability cannot drive it.
        var rig = new CoreRig("""
            {
              "screen": "in_match",
              "mode": { "map": "Tutorial", "difficulty": "Medium", "mode": "Sandbox", "flaggable": false },
              "match": { "cash": 650 },
              "towerTypes": [ { "id": "MonkeyAce", "name": "Monkey Ace", "cost": 800,
                "abilities": [ { "id": "CarpetBomb", "name": "Carpet Bomb", "cooldownSec": 60, "inputMode": "ParagonCarpetBombSelectMultiPoint" } ] } ],
              "towers": [ { "id": 1, "type": "MonkeyAce", "at": { "x": 0, "y": 40 } } ]
            }
            """);

        var a = AbilityOf(rig, 1, "CarpetBomb");
        Assert.Equal("other", (string?)a["target"]);
        Assert.Contains("Ace Paragon's Targeting button", (string?)a["unsupported"]);
        var r = rig.Run("use_ability", """{"tower":1}""");
        Assert.Equal("unsupported", r.ErrorCode);
        Assert.Contains("use_ability cannot use Carpet Bomb (ParagonCarpetBombSelectMultiPoint): Carpet Bomb's points are set through the Ace Paragon's Targeting button",
            (string?)r.Body["error"]!["message"]);
        Assert.Empty(rig.World.Actuated);
    }
}
