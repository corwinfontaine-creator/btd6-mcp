using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Core.Tests;

public class WireShapeTests
{
    [Fact]
    public void An_in_match_envelope_goes_on_the_wire_in_the_design_shape()
    {
        var envelope = new Envelope(
            Ok: true,
            Screen: new ScreenView(
                Id: ScreenIds.InMatch,
                Phase: MatchPhases.BetweenRounds,
                Mode: new ModeFacts("MonkeyMeadow", "Hard", "CHIMPS", Flaggable: false)),
            Seq: 1042,
            Result: new JsonObject { ["towerId"] = 7, ["cost"] = 255 },
            Match: new MatchView("m-7f3a", ActionsAllowed: true),
            Board: new BoardView(
                Cash: 395, Lives: 1, Round: 6, LastRound: 100, Speed: Speeds.Normal, AutoStart: false,
                Towers: new[]
                {
                    new TowerView(7, "DartMonkey", "0-0-0", new WorldPosition(-40, 20), "First",
                        Next: new double?[] { 140, 115, 85 }, Sell: 178, AbilitiesReady: new string[0]),
                }));

        // Hand-written from design §2.2 (nulls omitted on the wire).
        const string expected =
            "{\"ok\":true," +
            "\"screen\":{\"id\":\"in_match\",\"phase\":\"between_rounds\",\"transitioning\":false,\"loading\":false," +
            "\"mode\":{\"map\":\"MonkeyMeadow\",\"difficulty\":\"Hard\",\"mode\":\"CHIMPS\",\"flaggable\":false}}," +
            "\"seq\":1042," +
            "\"result\":{\"towerId\":7,\"cost\":255}," +
            "\"match\":{\"id\":\"m-7f3a\",\"actionsAllowed\":true}," +
            "\"board\":{\"cash\":395,\"lives\":1,\"round\":6,\"lastRound\":100,\"speed\":\"normal\",\"autoStart\":false," +
            "\"towers\":[{\"id\":7,\"type\":\"DartMonkey\",\"tiers\":\"0-0-0\",\"at\":{\"x\":-40,\"y\":20}," +
            "\"targeting\":\"First\",\"next\":[140,115,85],\"sell\":178,\"abilitiesReady\":[]}]}}";

        Assert.Equal(expected, Wire.Serialize(envelope));
    }
}
