using System.Linq;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Testing;

namespace Btd6Mcp.Core.Tests;

/// <summary>Seam 1: in-Match Plans through Dispatcher.Handle (design §4 a, §5).</summary>
public class PlayingTests
{
    // Hand-made fixture: prices are illustrative, as in design §4.
    private const string World = """
        {
          "screen": "in_match",
          "mode": { "map": "Tutorial", "difficulty": "Hard", "mode": "CHIMPS", "flaggable": false },
          "match": { "cash": 650, "lives": 1, "gameRound": 5, "gameEndRound": 99, "roundFrames": 120, "roundCash": 232 },
          "towerTypes": [ { "id": "DartMonkey", "name": "Dart Monkey", "cost": 255,
                            "upgrades": [[140, 220, 300, 1800, 15000], [115, 190, 400, 7000, 45500], [85, 230, 520, 2500, 32000]] } ],
          "track": [ { "x1": -200, "y1": -10, "x2": 200, "y2": 10 } ]
        }
        """;

    private static CoreRig Rig(string? patch = null) => new(patch ?? World);

    [Fact]
    public void Place_tower_resolves_the_name_waits_for_the_callback_and_reports_the_cost()
    {
        var rig = Rig();

        var r = rig.Run("place_tower", """{"towerType":"dart","at":{"x":-40,"y":20}}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(1, (int)r.Result!["towerId"]!);
        Assert.Equal("DartMonkey", (string?)r.Result["towerType"]);
        Assert.Equal(255, (double)r.Result["cost"]!);
        Assert.Equal(395, (double)r.Body["board"]!["cash"]!);
        Assert.Equal("[140,115,85]", r.Body["board"]!["towers"]![0]!["next"]!.ToJsonString());
    }

    [Fact]
    public void Place_tower_on_the_track_is_refused_with_nearest_valid_spots_and_charges_nothing()
    {
        var rig = Rig();

        var r = rig.Run("place_tower", """{"towerType":"Dart Monkey","at":{"x":0,"y":0}}""");

        Assert.Equal("rejected_by_game", r.ErrorCode);
        Assert.Equal("invalid_placement", (string?)r.Body["error"]!["details"]!["reason"]);
        var nearest = r.Body["error"]!["details"]!["nearest"]!.AsArray();
        Assert.Equal(3, nearest.Count);
        // The track covers |y| <= 10, so the nearest spots are 12 units above or below.
        Assert.All(nearest, n => Assert.True(System.Math.Abs((double)n!["y"]!) > 10));
        Assert.Equal(650, (double)r.Body["board"]!["cash"]!);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void Place_tower_with_too_little_cash_is_refused_by_the_game_callback()
    {
        var rig = Rig(World.Replace("\"cash\": 650", "\"cash\": 100"));

        var r = rig.Run("place_tower", """{"towerType":"DartMonkey","at":{"x":-40,"y":20}}""");

        Assert.Equal("rejected_by_game", r.ErrorCode);
        Assert.Equal("cannot_afford", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Equal(255, (double)r.Body["error"]!["details"]!["price"]!);
        Assert.Equal(100, (double)r.Body["error"]!["details"]!["have"]!);
    }

    [Fact]
    public void An_unknown_tower_type_is_unknown_name_with_suggestions()
    {
        var rig = Rig();

        var r = rig.Run("place_tower", """{"towerType":"Dark Monkee","at":{"x":-40,"y":20}}""");

        Assert.Equal("unknown_name", r.ErrorCode);
        Assert.Equal("DartMonkey", (string?)r.Body["error"]!["details"]!["suggestions"]![0]);
    }

    [Fact]
    public void A_callback_three_frames_late_still_completes_the_placement()
    {
        var rig = Rig(World.Replace("\"track\"", "\"scripts\": [{\"primitive\": \"Place\", \"frames\": 6}], \"track\""));

        var r = rig.Run("place_tower", """{"towerType":"DartMonkey","at":{"x":-40,"y":20}}""");

        Assert.True(r.Ok, r.Raw);
    }

    [Fact]
    public void A_callback_that_never_comes_times_out_after_thirty_frames()
    {
        var rig = Rig(World.Replace("\"track\"", "\"scripts\": [{\"primitive\": \"Place\", \"never\": true}], \"track\""));
        var start = rig.Frames.Frame;

        var r = rig.Run("place_tower", """{"towerType":"DartMonkey","at":{"x":-40,"y":20}}""");

        Assert.Equal("wait_timeout", r.ErrorCode);
        Assert.True((bool)r.Body["error"]!["retryable"]!);
        // The job runs in frame 1, then 30 frames of waiting: the timeout lands in frame 31.
        Assert.Equal(31, rig.Frames.Frame - start);
    }

    [Fact]
    public void With_waitMs_zero_a_slow_plan_answers_pending_and_await_collects_the_result()
    {
        var rig = Rig();

        var first = rig.Run("place_tower", """{"towerType":"DartMonkey","at":{"x":-40,"y":20}}""", waitMs: 0);
        Assert.True(first.Ok);
        Assert.Null(first.Result);
        Assert.Equal("t1", first.Ticket);

        var done = rig.Await("t1");
        Assert.True(done.Ok, done.Raw);
        Assert.Equal(1, (int)done.Result!["towerId"]!);

        // A ticket is kept after it ends: awaiting again answers the same.
        Assert.Equal(done.Raw, rig.Await("t1").Raw);
    }

    [Fact]
    public void Upgrade_to_target_tiers_buys_one_step_at_a_time()
    {
        var rig = Rig(World.Replace("\"track\"", "\"towers\": [{\"id\": 7, \"type\": \"DartMonkey\", \"at\": {\"x\": -40, \"y\": 20}}], \"track\""));

        var r = rig.Run("upgrade_tower", """{"tower":7,"to":"0-0-2"}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("0-0-2", (string?)r.Result!["tiers"]);
        Assert.Equal(315, (double)r.Result["spent"]!); // 85 + 230
        Assert.Equal(335, (double)r.Body["board"]!["cash"]!);
        Assert.Equal(new[] { 2, 2 }, rig.World.Actuated.OfType<Primitive.Upgrade>().Select(u => u.Path));
    }

    [Fact]
    public void Upgrade_stops_at_the_first_refused_step_and_reports_the_tiers_reached()
    {
        var rig = Rig(World.Replace("\"cash\": 650", "\"cash\": 195")
            .Replace("\"track\"", "\"towers\": [{\"id\": 7, \"type\": \"DartMonkey\", \"at\": {\"x\": -40, \"y\": 20}}], \"track\""));

        var r = rig.Run("upgrade_tower", """{"tower":7,"to":"0-0-2"}""");

        Assert.Equal("rejected_by_game", r.ErrorCode);
        var d = r.Body["error"]!["details"]!;
        Assert.Equal("cannot_afford", (string?)d["reason"]);
        Assert.Equal("0-0-1", (string?)d["reachedTiers"]);
        Assert.Equal(230, (double)d["price"]!);
        Assert.Equal(110, (double)d["have"]!);
        Assert.Equal(85, (double)d["spent"]!);
    }

    [Fact]
    public void Upgrade_a_tower_that_is_not_there_is_unknown_name()
    {
        var rig = Rig();
        Assert.Equal("unknown_name", rig.Run("upgrade_tower", """{"tower":99,"to":"1-0-0"}""").ErrorCode);
    }

    [Fact]
    public void Upgrade_with_malformed_tiers_is_400()
    {
        var rig = Rig();
        var r = rig.Run("upgrade_tower", """{"tower":7,"to":"9-9"}""");
        Assert.Equal(400, r.Status);
        Assert.Equal("/args/to", (string?)r.Body["details"]!["errors"]![0]!["pointer"]);
    }

    [Fact]
    public void Play_round_starts_the_round_waits_for_its_end_and_reports_it()
    {
        var rig = Rig();

        var r = rig.Run("play_round");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(6, (int)r.Result!["round"]!);
        Assert.Equal("round_end", (string?)r.Result["ended"]);
        Assert.Equal(0, (int)r.Result["livesLost"]!);
        Assert.Equal(232, (double)r.Result["cashEarned"]!);
        Assert.Equal(7, (int)r.Body["board"]!["round"]!);
        Assert.Equal("between_rounds", (string?)r.Body["screen"]!["phase"]);
    }

    [Fact]
    public void A_round_that_ends_inside_StartRound_is_still_seen()
    {
        // roundFrames 0: the game appends RoundEnded within the StartRound call, before any wait is registered.
        var rig = Rig(World.Replace("\"roundFrames\": 120", "\"roundFrames\": 0"));

        var r = rig.Run("play_round");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("round_end", (string?)r.Result!["ended"]);
    }

    [Fact]
    public void A_defeat_ends_play_round_as_a_result_not_an_error()
    {
        var rig = Rig(World.Replace("\"roundCash\": 232", "\"roundCash\": 232, \"leakPerRound\": 5"));

        var r = rig.Run("play_round");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("defeat", (string?)r.Result!["ended"]);
        Assert.Equal("defeat", (string?)r.Body["screen"]!["id"]);
    }

    [Fact]
    public void Surviving_the_last_round_is_victory()
    {
        var rig = Rig(World.Replace("\"gameRound\": 5", "\"gameRound\": 99"));

        var r = rig.Run("play_round");

        Assert.Equal("victory", (string?)r.Result!["ended"]);
        Assert.Equal("victory", (string?)r.Body["screen"]!["id"]);
    }

    [Fact]
    public void A_wait_ends_early_on_victory_and_restart_cancels_a_pending_wait()
    {
        var rig = Rig();
        Assert.True(rig.Run("start_round").Ok);
        var wait = rig.Run("await", """{"until":"match_end"}""", waitMs: 0);
        Assert.Equal("t2", wait.Ticket);

        var restart = rig.Run("restart");
        Assert.True(restart.Ok, restart.Raw);

        var cancelled = rig.Await("t2");
        Assert.Equal("cancelled", cancelled.ErrorCode);
        Assert.Equal("match_restarted", (string?)cancelled.Body["error"]!["details"]!["reason"]);
    }

    [Fact]
    public void Waiting_for_a_round_end_when_no_round_is_running_answers_at_once()
    {
        // Live, 58.2: a short Round ended before wait_for arrived (a fresh MCP server had no seq to
        // send), and the wait hung until its 600 s deadline. Between Rounds there is nothing to wait for.
        var rig = Rig();
        Assert.True(rig.Run("play_round").Ok);

        var r = rig.Run("await", """{"until":"round_end"}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("no_round_running", (string?)r.Result!["ended"]);
    }

    [Fact]
    public void Sell_reports_the_refund()
    {
        var rig = Rig(World.Replace("\"track\"", "\"towers\": [{\"id\": 7, \"type\": \"DartMonkey\", \"at\": {\"x\": -40, \"y\": 20}, \"invested\": 255}], \"track\""));

        var r = rig.Run("sell_tower", """{"tower":7}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal(178, (double)r.Result!["refund"]!); // 70 % of 255, rounded down
        Assert.Empty(r.Body["board"]!["towers"]!.AsArray());
    }

    [Fact]
    public void Slots_a_second_action_is_busy_while_a_read_interleaves()
    {
        var rig = Rig(World.Replace("\"track\"", "\"towers\": [{\"id\": 7, \"type\": \"DartMonkey\", \"at\": {\"x\": -40, \"y\": 20}}], \"track\""));

        var round = rig.Run("play_round", waitMs: 0);
        Assert.NotNull(round.Ticket);

        var busy = rig.Run("place_tower", """{"towerType":"DartMonkey","at":{"x":40,"y":40}}""");
        Assert.Equal("busy", busy.ErrorCode);
        Assert.Equal(round.Ticket, (string?)busy.Body["error"]!["details"]!["ticket"]);
        Assert.True((bool)busy.Body["error"]!["retryable"]!);

        var read = rig.Run("check_placement", """{"towerType":"DartMonkey","at":{"x":40,"y":40}}""");
        Assert.True(read.Ok, read.Raw);
        Assert.True((bool)read.Result!["canPlace"]!);
    }

    [Fact]
    public void Cancel_stops_a_running_plan()
    {
        var rig = Rig();
        var round = rig.Run("play_round", waitMs: 0);

        var c = rig.Send("cancel", $$"""{"ticket":"{{round.Ticket}}"}""");

        Assert.Equal("cancelled", c.ErrorCode);
        Assert.Equal("client", (string?)c.Body["error"]!["details"]!["reason"]);
    }

    [Fact]
    public void An_unknown_ticket_answers_cancelled_mod_restarted()
    {
        var rig = Rig();
        var r = rig.Await("t404");
        Assert.Equal("cancelled", r.ErrorCode);
        Assert.Equal("mod_restarted", (string?)r.Body["error"]!["details"]!["reason"]);
    }

    [Fact]
    public void A_step_that_throws_is_game_exception_and_the_next_plan_runs()
    {
        var rig = Rig(World.Replace("\"track\"", "\"scripts\": [{\"primitive\": \"Place\", \"throw\": \"Il2Cpp boom\"}], \"track\""));

        var boom = rig.Run("place_tower", """{"towerType":"DartMonkey","at":{"x":-40,"y":20}}""");
        Assert.Equal("game_exception", boom.ErrorCode);
        Assert.Equal("InvalidOperationException", (string?)boom.Body["error"]!["details"]!["type"]);

        var next = rig.Run("place_tower", """{"towerType":"DartMonkey","at":{"x":-40,"y":20}}""");
        Assert.True(next.Ok, next.Raw);
    }

    [Fact]
    public void A_degraded_capability_makes_exactly_the_plans_that_need_it_unsupported()
    {
        var rig = new CoreRig(World, degraded: new() { ["prim.Upgrade"] = "UpgradeTower not found" });

        var up = rig.Run("upgrade_tower", """{"tower":1,"to":"1-0-0"}""");
        Assert.Equal("unsupported", up.ErrorCode);
        Assert.Equal("prim.Upgrade", (string?)up.Body["error"]!["details"]!["capability"]);
        Assert.Equal("UpgradeTower not found", (string?)up.Body["error"]!["details"]!["reason"]);

        Assert.True(rig.Run("place_tower", """{"towerType":"DartMonkey","at":{"x":-40,"y":20}}""").Ok);
    }

    [Fact]
    public void A_screen_change_mid_plan_fails_wrong_screen()
    {
        // The placement callback arrives late, and the defeat Screen appears in between.
        var rig = Rig(World.Replace("\"track\"", "\"scripts\": [{\"primitive\": \"Place\", \"frames\": 10}], \"track\""));
        var pending = rig.Run("place_tower", """{"towerType":"DartMonkey","at":{"x":-40,"y":20}}""", waitMs: 0);
        rig.World.Apply(new System.Text.Json.Nodes.JsonObject { ["op"] = "setScreen", ["value"] = "defeat" });

        var r = rig.Await(pending.Ticket!);

        Assert.Equal("wrong_screen", r.ErrorCode);
        Assert.Equal("defeat", (string?)r.Body["error"]!["details"]!["actual"]);
        Assert.Equal("defeat_continue", (string?)r.Body["error"]!["details"]!["suggest"]);
    }

    private const string Mortar = """
        {
          "screen": "in_match",
          "mode": { "map": "Tutorial", "difficulty": "Easy", "mode": "Standard", "flaggable": false },
          "match": { "cash": 650, "roundFrames": 100000 },
          "towerTypes": [ { "id": "MortarMonkey", "name": "Mortar Monkey", "cost": 600, "canTargetPoint": true,
                            "targeting": ["First", "Last", "Strong"],
                            "abilities": [ { "id": "Bombardment", "name": "Artillery Bombardment", "cooldownSec": 2 } ] } ],
          "towers": [ { "id": 4, "type": "MortarMonkey", "at": { "x": 0, "y": 60 } } ]
        }
        """;

    [Fact]
    public void Set_targeting_resolves_the_targeting_name_and_sets_a_target_point()
    {
        var rig = new CoreRig(Mortar);

        var r = rig.Run("set_targeting", """{"tower":4,"targeting":"strong","at":{"x":10,"y":-20}}""");

        Assert.True(r.Ok, r.Raw);
        Assert.Equal("Strong", (string?)r.Result!["targeting"]);
        Assert.Equal("Strong", (string?)r.Body["board"]!["towers"]![0]!["targeting"]);
        Assert.Equal(new[] { "SetTargeting", "SetTargetPoint" }, rig.World.Actuated.Select(p => p.GetType().Name));
    }

    [Fact]
    public void An_ability_on_cooldown_is_not_ready()
    {
        var rig = new CoreRig(Mortar);

        Assert.True(rig.Run("use_ability", """{"tower":4}""").Ok);
        var again = rig.Run("use_ability", """{"tower":4,"ability":"artillery"}""");

        Assert.Equal("not_ready", (string?)again.Body["error"]!["details"]!["reason"]);
        // Cooldowns tick only while a Round runs (live, 58.2).
        Assert.True(rig.Run("start_round", "{}").Ok);
        rig.Step(2 * 60 + 1);
        Assert.True(rig.Run("use_ability", """{"tower":4,"ability":"Bombardment"}""").Ok);
    }

    [Fact]
    public void Set_speed_sets_fast_forward_and_auto_start()
    {
        var rig = new CoreRig(Mortar);

        var r = rig.Run("set_speed", """{"fastForward":true,"autoStart":true}""");

        Assert.Equal("""{"speed":"fast","autoStart":true}""", r.Result!.ToJsonString());
    }

    [Fact]
    public void Play_round_past_its_timeout_is_wait_timeout_with_the_board_facts()
    {
        var rig = new CoreRig(Mortar);

        var r = rig.Run("play_round", """{"timeoutSec":2}""");

        Assert.Equal("wait_timeout", r.ErrorCode);
        Assert.Equal(650, (double)r.Body["error"]!["details"]!["cash"]!);
        Assert.Equal(1, (int)r.Body["error"]!["details"]!["round"]!);
    }

    [Fact]
    public void A_ticket_is_forgotten_sixty_seconds_after_it_ends()
    {
        var rig = new CoreRig(Mortar);
        Assert.True(rig.Run("sell_tower", """{"tower":4}""").Ok);

        rig.Step(61 * 60);

        Assert.Equal("mod_restarted", (string?)rig.Await("t1").Body["error"]!["details"]!["reason"]);
    }

    // Two Bomb Shooters: #1 already holds the middle Tier 5; the game locks it for #2 (live, 58.2).
    private const string TwoBombs = """
        {
          "screen": "in_match",
          "mode": { "map": "Tutorial", "difficulty": "Hard", "mode": "Standard", "flaggable": false },
          "match": { "cash": 100000, "lives": 100, "gameRound": 5, "gameEndRound": 99 },
          "towerTypes": [ { "id": "BombShooter", "name": "Bomb Shooter", "cost": 565,
                            "upgrades": [[380, 700, 1300, 3240, 59400], [300, 430, 1080, 10800, 28080], [215, 325, 865, 3240, 37800]] } ],
          "towers": [ { "id": 1, "type": "BombShooter", "tiers": "0-5-0", "at": { "x": -40, "y": 20 } },
                      { "id": 2, "type": "BombShooter", "tiers": "0-4-0", "at": { "x": 40, "y": 20 } } ]
        }
        """;

    [Fact]
    public void A_tier_5_another_tower_of_the_type_holds_is_reported_as_taken_by_it_not_as_locked()
    {
        var rig = new CoreRig(TwoBombs);

        var reply = rig.Send("observe", """{"lenses":["tower"],"args":{"tower":2}}""");

        var middle = reply.Body["data"]!["tower"]!["paths"]![1]!;
        Assert.False((bool)middle["allowed"]!);
        Assert.Equal("tier5_taken", (string?)middle["reason"]);
        Assert.Equal(1, (int)middle["heldBy"]!);
        var top = reply.Body["data"]!["tower"]!["paths"]![0]!;
        Assert.Null(top["heldBy"]);
    }

    [Fact]
    public void Upgrading_to_a_tier_5_another_tower_holds_is_refused_as_taken_and_charges_nothing()
    {
        var rig = new CoreRig(TwoBombs);

        var r = rig.Run("upgrade_tower", """{"tower":2,"to":"0-5-0"}""");

        Assert.Equal("rejected_by_game", r.ErrorCode);
        Assert.Equal("tier5_taken", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Equal(1, (int)r.Body["error"]!["details"]!["heldBy"]!);
        Assert.Equal("Stopped at 0-4-0: only one Bomb Shooter middle 5 per Match: Bomb Shooter #1 has it.", (string?)r.Body["error"]!["message"]);
        Assert.Empty(rig.World.ActuatedActions);
    }

    [Fact]
    public void A_taken_tier_5_the_game_reports_as_blocked_rather_than_locked_is_still_reported_as_taken()
    {
        // Which of IsUpgradeLocked and IsUpgradeBlocked refuses a taken Tier 5 is a belief (research 07).
        var rig = new CoreRig(TwoBombs.Replace("\"screen\"", "\"tier5TakenReason\": \"tier_blocked\", \"screen\""));

        var reply = rig.Send("observe", """{"lenses":["tower"],"args":{"tower":2}}""");

        var middle = reply.Body["data"]!["tower"]!["paths"]![1]!;
        Assert.Equal("tier5_taken", (string?)middle["reason"]);
        Assert.Equal(1, (int)middle["heldBy"]!);
    }
}
