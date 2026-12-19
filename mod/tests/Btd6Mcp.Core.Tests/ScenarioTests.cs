using System.Linq;
using Btd6Mcp.Testing;

namespace Btd6Mcp.Core.Tests;

/// <summary>Seam 1: every hand-made scenario in protocol/scenarios, straight into Dispatcher.Handle.</summary>
public class ScenarioTests
{
    public static TheoryData<string> Names()
    {
        var d = new TheoryData<string>();
        foreach (var s in Scenarios.LoadAll()) d.Add(s.Name);
        return d;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Scenario_holds_through_the_dispatcher(string name)
    {
        var scenario = Scenarios.LoadAll().Single(s => s.Name == name);
        Scenarios.Run(scenario, CoreRig.For(scenario));
    }

    [Fact]
    public void Scenario_names_match_their_file_names()
    {
        foreach (var s in Scenarios.LoadAll())
            Assert.Equal(System.IO.Path.GetFileNameWithoutExtension(s.File), s.Name);
    }
}
