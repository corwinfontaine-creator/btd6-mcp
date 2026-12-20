using System.Linq;
using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Testing;

namespace Btd6Mcp.Core.Tests;

/// <summary>
/// Seam 1: use_power through the game's own power and placement modes, as research 10 found the
/// game commits each Power: with no position (Monkey Boost, Cash Drop, Dart Time), at a point on the
/// Track (Road Spikes, Glue Trap, MOAB Mine), or placed like a Tower (Energising Totem). No input
/// class has run live yet, so most tests turn the class they use on.
/// </summary>
public class PowerTests
{
    // Hand-made fixture: counts are illustrative, not game data (ADR 0006). The Track is the band
    // y in [-10, 10]. The owned Powers are the seven research 10 used.
    private const string World = """
        {
          "screen": "in_match", "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false },
          "match": { "cash": 650, "roundFrames": 100000 },
          "towerTypes": [ { "id": "DartMonkey", "name": "Dart Monkey", "cost": 200 } ],
          "powers": [
            { "id": "MonkeyBoost", "name": "Monkey Boost", "count": 3 },
            { "id": "EnergisingTotem", "name": "Energising Totem", "count": 3 },
            { "id": "CashDrop", "name": "Cash Drop", "count": 1 },
            { "id": "DartTime", "name": "Dart Time", "count": 2 },
            { "id": "MoabMine", "name": "MOAB Mine", "count": 2 },
            { "id": "GlueTrap", "name": "Glue Trap", "count": 2 },
            { "id": "RoadSpikes", "name": "Road Spikes", "count": 2 },
            { "id": "Thrive", "name": "Thrive", "count": 0 },
            { "id": "PowerOfTheFuture", "name": "Power Of The Future", "count": 1 }
          ],
          "track": [ { "x1": -200, "y1": -10, "x2": 200, "y2": 10 } ]
        }
        """;

    private const string Instant = "prim.PrimePower.instant";
    private const string Track = "prim.PrimePower.track";
    private const string Placement = "prim.PrimePower.placement";

    private static CoreRig Rig(params string[] enabled) => RigOf(World, enabled);

    private static CoreRig RigOf(string world, params string[] enabled)
    {
        var spec = WorldSpec.Parse(world);
        spec.Enabled.AddRange(enabled);
        return new CoreRig(spec);
    }

    private static int Owned(CoreRig rig, string power) =>
        (int)rig.Observe("inventory").Body["data"]!["inventory"]!["powers"]!.AsArray().First(p => (string?)p!["id"] == power)!["count"]!;

    private static string[] Actuated(CoreRig rig) => rig.World.Actuated.Select(p => p.GetType().Name).ToArray();

    // ---------------- one capability per input class ----------------

    [Theory]
    [InlineData("MonkeyBoost", null, Instant)]
    [InlineData("RoadSpikes", """{"x":-80,"y":0}""", Track)]
    [InlineData("EnergisingTotem", """{"x":130,"y":90}""", Placement)]
    public void A_power_whose_input_class_has_not_run_live_is_unsupported_and_nothing_is_primed(string power, string? at, string capability)
    {
        // Research 10 §5: live, 58.2, every owned Power primed and none committed.
        var rig = Rig();

        var r = rig.Run("use_power", at is null ? $$"""{"power":"{{power}}"}""" : $$"""{"power":"{{power}}","at":{{at}}}""");

        Assert.Equal("unsupported", r.ErrorCode);
        Assert.Equal(capability, (string?)r.Body["error"]!["details"]!["capability"]);
        Assert.True((bool)r.Body["error"]!["details"]!["unproven"]!);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void Hello_reports_each_power_input_class_degraded_until_a_live_run_proves_it()
    {
        var caps = Rig().Send("hello", "{}").Body["capabilities"]!;

        foreach (var c in new[] { Instant, Track, Placement, "prim.PrimePower.other" })
            Assert.NotNull(caps[c]!["degraded"]);
    }

    [Fact]
    public void Proving_one_power_input_class_does_not_switch_on_another()
    {
        var rig = Rig(Instant);

        var r = rig.Run("use_power", """{"power":"RoadSpikes","at":{"x":-80,"y":0}}""");

        Assert.Equal("unsupported", r.ErrorCode);
        Assert.Equal(Track, (string?)r.Body["error"]!["details"]!["capability"]);
    }

    [Fact]
    public void A_power_the_mod_has_not_mapped_is_unsupported_under_prim_PrimePower_other()
    {
        var rig = Rig(Instant, Track, Placement);

        var r = rig.Run("use_power", """{"power":"PowerOfTheFuture","at":{"x":0,"y":50}}""");

        Assert.Equal("unsupported", r.ErrorCode);
        Assert.Equal("prim.PrimePower.other", (string?)r.Body["error"]!["details"]!["capability"]);
        Assert.Empty(rig.World.Actuated);
    }

    // ---------------- each input class, committed the way the game commits it ----------------

    [Fact]
    public void Road_spikes_on_the_track_are_used_and_the_point_is_not_claimed_as_read_back()
    {
        var rig = Rig(Track);

        var r = rig.Run("use_power", """{"power":"road spikes","at":{"x":-80,"y":0}}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("RoadSpikes", (string?)r.Result!["power"]);
        Assert.Equal("track", (string?)r.Result["input"]);
        Assert.Equal(1, (int)r.Result["consumed"]!);
        Assert.Equal(1, (int)r.Result["remaining"]!);
        // The game places a projectile, not a Tower, and the mod cannot read where (research 10 §3).
        Assert.False((bool)r.Result["readBack"]!);
        Assert.Null(r.Result["at"]);
        Assert.Equal(new[] { "Prime", "Commit" }, Actuated(rig));
    }

    [Fact]
    public void A_track_power_off_the_track_is_refused_uses_nothing_and_closes_the_power_mode()
    {
        var rig = Rig(Track);

        var r = rig.Run("use_power", """{"power":"GlueTrap","at":{"x":22,"y":-40}}""");

        Assert.Equal("rejected_by_game", r.ErrorCode);
        Assert.Equal("invalid_placement", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Contains("Nothing was used", (string?)r.Body["error"]!["message"]);
        Assert.Equal(2, Owned(rig, "GlueTrap"));
        Assert.Equal(new[] { "Prime", "Commit", "CancelPrime" }, Actuated(rig));
    }

    [Fact]
    public void A_track_power_on_the_track_that_the_match_has_none_left_of_is_not_blamed_on_the_point()
    {
        // Research 10 §2.2 step 3: CheckAndConsumePower (the Match's own HasInventory) can say no
        // with the point on the Track; the game keeps its power mode open either way.
        var rig = RigOf(World.Replace("\"RoadSpikes\", \"name\": \"Road Spikes\", \"count\": 2",
            "\"RoadSpikes\", \"name\": \"Road Spikes\", \"count\": 2, \"matchLeft\": 0"), Track);

        var r = rig.Run("use_power", """{"power":"RoadSpikes","at":{"x":-80,"y":0}}""");

        Assert.Equal("rejected_by_game", r.ErrorCode);
        Assert.Equal("other", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Contains("Match", (string?)r.Body["error"]!["message"]);
        Assert.Equal(2, Owned(rig, "RoadSpikes"));
        Assert.Equal(new[] { "Prime", "Commit", "CancelPrime" }, Actuated(rig));
    }

    [Fact]
    public void Energising_totem_stands_where_the_game_placed_it_read_back_from_the_new_tower()
    {
        // The game may move the Placement Ghost before it places (TryPlace's snap to
        // lastValidPosition, research 09): the result is where the Tower stands, not the point asked.
        var rig = RigOf(World.Replace("\"track\":", "\"placementSnap\": 10, \"track\":"), Placement);

        var r = rig.Run("use_power", """{"power":"Energising Totem","at":{"x":131,"y":88}}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("placement", (string?)r.Result!["input"]);
        var tower = (int)r.Result["towerId"]!;
        Assert.Equal(130, (double)r.Result["at"]!["x"]!);
        Assert.Equal(90, (double)r.Result["at"]!["y"]!);
        Assert.Null(r.Result["readBack"]);
        Assert.Equal(2, (int)r.Result["remaining"]!);
        Assert.Contains(r.Body["board"]!["towers"]!.AsArray(), t => (int)t!["id"]! == tower);
    }

    [Fact]
    public void Energising_totem_on_the_track_is_refused_places_nothing_and_closes_the_placement_mode()
    {
        var rig = Rig(Placement);

        var r = rig.Run("use_power", """{"power":"EnergisingTotem","at":{"x":0,"y":0}}""");

        Assert.Equal("invalid_placement", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Equal(3, Owned(rig, "EnergisingTotem"));
        Assert.Empty(r.Body["board"]!["towers"]!.AsArray());
        Assert.Equal(new[] { "Prime", "Commit", "CancelPrime" }, Actuated(rig));
        // Nothing is left primed: a plain placement works.
        Assert.True(rig.Run("place_tower", """{"towerType":"DartMonkey","at":{"x":-40,"y":40}}""").Ok);
    }

    [Fact]
    public void Monkey_boost_takes_no_position_and_is_used_once()
    {
        var rig = Rig(Instant);

        var r = rig.Run("use_power", """{"power":"MonkeyBoost"}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("instant", (string?)r.Result!["input"]);
        Assert.Equal(2, (int)r.Result["remaining"]!);
        Assert.Null(r.Result["readBack"]);
        Assert.Null(r.Result["at"]);
    }

    [Theory]
    [InlineData("""{"power":"CashDrop","at":{"x":0,"y":50}}""", Instant)]
    [InlineData("""{"power":"MoabMine"}""", Track)]
    [InlineData("""{"power":"EnergisingTotem"}""", Placement)]
    public void Arguments_that_do_not_fit_the_input_class_are_refused_before_anything_is_primed(string args, string capability)
    {
        var rig = Rig(capability);

        var r = rig.Run("use_power", args);

        Assert.Equal("rejected_by_game", r.ErrorCode);
        Assert.Equal("mod", (string?)r.Body["error"]!["details"]!["refusedBy"]);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void A_power_with_none_owned_is_none_owned_and_primes_nothing()
    {
        var rig = Rig(Instant);

        var r = rig.Run("use_power", """{"power":"Thrive"}""");

        Assert.Equal("none_owned", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Empty(rig.World.Actuated);
    }

    // ---------------- what the game does that the mod does not control ----------------

    [Fact]
    public void In_sandbox_a_used_power_that_the_game_leaves_on_the_profile_is_reported_as_used_and_not_consumed()
    {
        // Research 10 §2.4 (Medium): PowerUseSuccess skips Btd6Player.ConsumePower when the menu's
        // dontUsePlayerInventory flag is set, which this belief takes Sandbox to set.
        var rig = RigOf(World.Replace("\"mode\": \"Standard\"", "\"mode\": \"Sandbox\""), Track);

        var r = rig.Run("use_power", """{"power":"RoadSpikes","at":{"x":-80,"y":0}}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(1, (int)r.Result!["used"]!);
        Assert.Equal(0, (int)r.Result["consumed"]!);
        Assert.Equal(2, (int)r.Result["remaining"]!);
        Assert.Equal(2, Owned(rig, "RoadSpikes"));
    }

    [Fact]
    public void In_sandbox_a_commit_refused_for_another_reason_does_not_claim_nothing_was_used()
    {
        // The Profile does not move in Sandbox (research 10 §2.4), so an unchanged count proves
        // nothing: GameWorld refuses with other when the game left its mode but no count could show a use.
        var world = World.Replace("\"mode\": \"Standard\"", "\"mode\": \"Sandbox\"")
            .Replace("\"track\":", "\"scripts\": [ { \"primitive\": \"Commit\", \"reject\": \"other\" } ], \"track\":");
        var rig = RigOf(world, Instant);

        var r = rig.Run("use_power", """{"power":"DartTime"}""");

        Assert.Equal("other", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.DoesNotContain("Nothing was used", (string?)r.Body["error"]!["message"]);
        Assert.Contains("Profile", (string?)r.Body["error"]!["message"]);
    }

    [Fact]
    public void A_prime_that_does_not_take_because_the_pointer_is_off_the_map_is_ui_changed_and_leaves_nothing_primed()
    {
        // Research 10 §2.1, H4: CheckPrimes enters power mode only while the real pointer is over the map.
        var spec = WorldSpec.Parse(World);
        spec.Enabled.Add(Track);
        spec.PointerOffMap = true;
        var rig = new CoreRig(spec);

        var r = rig.Run("use_power", """{"power":"RoadSpikes","at":{"x":-80,"y":0}}""");

        Assert.Equal("ui_changed", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Contains("pointer", (string?)r.Body["error"]!["message"]);
        // The refusal comes only after GameWorld's own wait for the power mode, so the receipt was
        // pending meanwhile and the runner closes the prime as well.
        Assert.Equal(new[] { "Prime", "CancelPrime" }, Actuated(rig));
        Assert.True(rig.Run("place_tower", """{"towerType":"DartMonkey","at":{"x":-40,"y":40}}""").Ok);
    }
}
