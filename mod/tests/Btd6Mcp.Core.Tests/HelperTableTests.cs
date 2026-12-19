using System.Collections.Generic;
using System.Linq;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Helpers;

namespace Btd6Mcp.Core.Tests;

/// <summary>Internal seams where a table is clearer than a scenario (design §5).</summary>
public class HelperTableTests
{
    private static readonly NameEntry[] Towers =
    {
        new("DartMonkey", "Dart Monkey"), new("BoomerangMonkey", "Boomerang Monkey"), new("NinjaMonkey", "Ninja Monkey"),
        new("MonkeySub", "Monkey Sub"), new("Tutorial", "Monkey Meadow"),
    };

    [Theory]
    [InlineData("Dart Monkey", "DartMonkey")]
    [InlineData("dart-monkey", "DartMonkey")]
    [InlineData("DARTMONKEY", "DartMonkey")]
    [InlineData("monkey meadow", "Tutorial")]
    [InlineData("Tutorial", "Tutorial")]
    public void Names_fold_case_spaces_and_punctuation_to_an_exact_match(string input, string id)
    {
        Assert.Equal(new NameMatch.Exact(id), NameResolver.Resolve(input, Towers));
    }

    [Theory]
    [InlineData("dart", "DartMonkey")]
    [InlineData("ninja", "NinjaMonkey")]
    [InlineData("sub", "MonkeySub")]
    public void A_part_of_one_name_is_unique(string input, string id)
    {
        Assert.Equal(new NameMatch.Unique(id), NameResolver.Resolve(input, Towers));
    }

    [Fact]
    public void A_part_of_several_names_is_ambiguous()
    {
        var r = Assert.IsType<NameMatch.Ambiguous>(NameResolver.Resolve("monkey", Towers));
        Assert.Contains("Tutorial", r.Ids); // prefixes win: "Monkey Sub" and "Monkey Meadow"
        Assert.Contains("MonkeySub", r.Ids);
    }

    [Fact]
    public void No_match_suggests_the_closest_by_edit_distance()
    {
        var r = Assert.IsType<NameMatch.Unknown>(NameResolver.Resolve("Darth Monkee", Towers));
        Assert.Equal("DartMonkey", r.Suggestions[0]);
        Assert.Equal(3, r.Suggestions.Count);
    }

    [Theory]
    [InlineData("0-0-0", "0-0-2", new[] { 2, 2 })]
    [InlineData("0-0-0", "2-0-4", new[] { 0, 0, 2, 2, 2, 2 })]
    [InlineData("0-0-0", "0-4-2", new[] { 2, 2, 1, 1, 1, 1 })] // the crosspath first
    [InlineData("1-0-0", "1-0-0", new int[0])]
    public void Upgrades_take_one_path_to_its_target_lowest_target_first(string now, string target, int[] paths)
    {
        Assert.Equal(paths, Assert.IsType<UpgradePlan.Steps>(UpgradePlanner.Plan(now, target)).Paths);
    }

    [Theory]
    [InlineData("0-2-0", "0-1-0")]
    [InlineData("0-0-0", "0-0-6")]
    [InlineData("0-0-0", "002")]
    public void Lower_or_malformed_targets_are_invalid(string now, string target)
    {
        Assert.IsType<UpgradePlan.Invalid>(UpgradePlanner.Plan(now, target));
    }

    private static readonly string[] Screens =
    {
        "title", "main_menu", "map_select", "difficulty_select", "mode_select", "hero_select", "monkey_knowledge", "store",
        "other_menu", "loading", "in_match", "victory", "defeat",
    };

    public static IEnumerable<object[]> FromMatchScreens() =>
        from f in new[] { "in_match", "victory", "defeat" } from t in Screens select new object[] { f, t };

    [Theory]
    [MemberData(nameof(FromMatchScreens))]
    public void A_route_never_leaves_a_match_implicitly(string from, string to)
    {
        Assert.Equal(new Route.Unreachable("quit"), ScreenRoutes.Plan(from, to));
    }

    [Fact]
    public void Menu_routes_open_the_target_menu_and_never_enter_a_match()
    {
        Assert.Equal(new[] { new MenuStep("KnowledgeMainUI", "monkey_knowledge") },
            Assert.IsType<Route.Steps>(ScreenRoutes.Plan("main_menu", "monkey_knowledge")).Hops);
        Assert.Empty(Assert.IsType<Route.Steps>(ScreenRoutes.Plan("store", "store")).Hops);
        Assert.IsType<Route.Unreachable>(ScreenRoutes.Plan("main_menu", "in_match"));
    }

    [Fact]
    public void The_title_screen_is_left_by_pressing_start_then_routed_like_the_main_menu()
    {
        Assert.Equal(new[] { new MenuStep(null, "main_menu", "title:start") },
            Assert.IsType<Route.Steps>(ScreenRoutes.Plan("title", "main_menu")).Hops);
        Assert.Equal(new[] { new MenuStep(null, "main_menu", "title:start"), new MenuStep("HeroDetailsUI", "hero_select") },
            Assert.IsType<Route.Steps>(ScreenRoutes.Plan("title", "hero_select")).Hops);
        Assert.Empty(Assert.IsType<Route.Steps>(ScreenRoutes.Plan("title", "title")).Hops);
        Assert.IsType<Route.Unreachable>(ScreenRoutes.Plan("title", "in_match"));
        Assert.IsType<Route.Unreachable>(ScreenRoutes.Plan("loading", "main_menu"));
    }

    /// <summary>World to top-left pixel for a 1920×1080 frame: scale 6, y flipped, centred.</summary>
    private static SamplePair Sample(double x, double y, double noise = 0) =>
        new(new WorldPosition(x, y), 6 * x + 960 + noise, 1080 - (-6 * y + 540) + noise); // screen points: bottom-left origin

    [Fact]
    public void The_fit_recovers_a_flipped_transform_and_drops_one_outlier()
    {
        var samples = new List<SamplePair>();
        for (var i = 0; i < 20; i++) samples.Add(Sample(-140 + 15 * i, -100 + 11 * ((i * 7) % 19)));
        samples[5] = Sample(samples[5].World.X, samples[5].World.Y, noise: 80); // 1 of 20: a 5 % outlier

        var fit = AffineFit.Fit(samples, 1080)!;

        Assert.Equal(new[] { 6.0, 0, 960, 0, -6.0, 540 }, fit.WorldToPixel);
        Assert.Equal(0, fit.ResidualPx);
        Assert.Equal(19, fit.Used);
    }

    /// <summary>
    /// GameWorld reports Unity screen points (origin bottom-left, y up) and the server draws on the
    /// JPEG (origin top-left, y down). The fit it receives must point y DOWN in image pixels.
    /// </summary>
    [Fact]
    public void Bottom_left_screen_samples_yield_a_top_left_image_transform()
    {
        // World y up = screen y up: a World Position 10 units higher is 50 screen points higher.
        const int height = 600;
        var samples = new[] { (0.0, 0.0), (10.0, 0.0), (0.0, 10.0), (-20.0, 30.0), (40.0, -15.0) }
            .Select(w => new SamplePair(new WorldPosition(w.Item1, w.Item2), 400 + 5 * w.Item1, 300 + 5 * w.Item2))
            .ToList();
        // The top screen row (bottom-left y = height) is world y = 60.
        samples.Add(new SamplePair(new WorldPosition(0, 60), 400, height));

        var m = AffineFit.Fit(samples, height)!.WorldToPixel;

        Assert.Equal(new[] { 5.0, 0, 400, 0, -5.0, 300 }, m);
        Assert.True(m[4] < 0, "image y must grow downward as world y grows upward");
        Assert.Equal(0, m[3] * 0 + m[4] * 60 + m[5]); // the top screen row is image row 0
        Assert.Equal(height, m[3] * 0 + m[4] * -60 + m[5]); // the bottom screen row is image row `height`
    }

    [Fact]
    public void Collinear_samples_cannot_be_fitted()
    {
        Assert.Null(AffineFit.Fit(new[] { Sample(0, 0), Sample(10, 10), Sample(20, 20) }, 1080));
    }

    [Fact]
    public void Placement_candidates_start_four_units_out_and_stop_at_forty()
    {
        var c = PlacementAdvisor.Candidates(new WorldPosition(0, 0)).ToList();
        double D(WorldPosition p) => System.Math.Sqrt(p.X * p.X + p.Y * p.Y);
        Assert.Equal(4, D(c[0]), 1);
        Assert.Equal(40, D(c[^1]), 1);
        Assert.True(c.Zip(c.Skip(1)).All(p => D(p.First) <= D(p.Second) + 0.15));
    }
}
