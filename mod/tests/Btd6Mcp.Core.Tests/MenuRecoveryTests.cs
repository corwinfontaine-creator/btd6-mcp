using System.Linq;
using Btd6Mcp.Testing;

namespace Btd6Mcp.Core.Tests;

/// <summary>
/// Seam 1: a menu that never finishes opening (live, 58.2: a quote-only purchase opened a menu name
/// the game did not know and left it transitioning for ever) must not leave the game stuck.
/// </summary>
public class MenuRecoveryTests
{
    private const string Shop = """
        {
          "screen": "main_menu",
          "stuckMenus": ["KnowledgeMainUI"],
          "profile": { "monkeyMoney": 1000, "knowledgePoints": 4 },
          "shelf": [ { "kind": "monkey_knowledge", "id": "MoreCash", "name": "More Cash", "price": 1 } ]
        }
        """;

    private const string Item = """{"item":{"kind":"monkey_knowledge","id":"More Cash"}}""";

    [Fact]
    public void A_menu_that_never_settles_is_closed_back_to_the_main_menu_and_the_plan_fails_ui_changed()
    {
        var rig = new CoreRig(Shop);
        var start = rig.Frames.Frame;

        var r = rig.Run("purchase", Item, confirm: false);

        Assert.Equal("rejected_by_game", r.ErrorCode);
        Assert.Equal("ui_changed", (string?)r.Body["error"]!["details"]!["reason"]);
        Assert.Equal(new[] { "OpenMenu", "CloseMenus" }, rig.World.Actuated.Select(p => p.GetType().Name));
        Assert.InRange(rig.Frames.Frame - start, 290, 420); // gave the menu about 5 s
        Assert.Equal("main_menu", (string?)r.Body["screen"]!["id"]);
        Assert.False((bool)r.Body["screen"]!["transitioning"]!);
    }

    [Fact]
    public void After_the_recovery_the_next_plan_is_not_refused_as_not_settled()
    {
        var rig = new CoreRig(Shop);
        rig.Run("purchase", Item, confirm: false);

        var next = rig.Run("choose_hero", """{"hero":"Quincy"}""");

        Assert.NotEqual("not_settled", next.ErrorCode);
    }

    [Fact]
    public void A_purchase_kind_whose_shop_is_not_pinned_is_unsupported_and_touches_nothing()
    {
        var rig = new CoreRig(Shop.Replace("\"stuckMenus\": [\"KnowledgeMainUI\"],", ""),
            new() { ["prim.PressButton.shop_monkey_knowledge"] = "the Monkey Knowledge buy button is not pinned" });

        var r = rig.Run("purchase", Item, confirm: false);

        Assert.Equal("unsupported", r.ErrorCode);
        Assert.Contains("not pinned", (string?)r.Body["error"]!["message"]);
        Assert.Empty(rig.World.Actuated);
    }

    [Fact]
    public void A_menu_whose_name_is_not_pinned_is_never_opened()
    {
        var rig = new CoreRig(Shop.Replace("\"stuckMenus\": [\"KnowledgeMainUI\"],", ""),
            new() { ["prim.OpenMenu.monkey_knowledge"] = "no source opens it" });

        var r = rig.Run("purchase", Item, confirm: false);

        Assert.Equal("unsupported", r.ErrorCode);
        Assert.Empty(rig.World.Actuated);
    }
}
