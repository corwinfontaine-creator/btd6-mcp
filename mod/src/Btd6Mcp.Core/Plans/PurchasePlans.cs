using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Helpers;
using Btd6Mcp.Core.Purchases;
using static Btd6Mcp.Core.Plans.PlanCatalog;

namespace Btd6Mcp.Core.Plans;

/// <summary>
/// The two Purchase Plans. Both are two-phase (design §4 b): without <c>confirm: true</c> and a
/// live quote id they answer <c>confirmation_required</c> with a quote and press nothing.
/// Everything goes through the game's own buy buttons, at the price the game shows (ADR 0004).
/// </summary>
internal static class PurchasePlans
{
    public static IEnumerable<PlanSpec> All() => new[] { DefeatContinue(), Purchase() };

    /// <summary>Phase 1 or phase 2 of a Purchase. Returns only when the buy button may be pressed.</summary>
    private static void QuoteOrProceed(PlanContext ctx, string item, double price, string currency, double balance, string screen)
    {
        if (ctx.Confirm != true || ctx.QuoteId is null)
            throw ConfirmationRequired(ctx.Desk.Issue(item, price, currency, balance, screen));
        switch (ctx.Desk.Redeem(ctx.QuoteId, item, price, balance, screen))
        {
            case Redemption.Proceed:
                return;
            case Redemption.PriceChanged pc:
                throw new PlanFailedException(ErrorCodes.PriceChanged,
                    $"The price of {item} is now {price} {currency}; nothing was bought. Ask again with the new quote.",
                    new JsonObject { ["quote"] = QuoteNode(pc.Fresh) });
            case Redemption.Expired:
                throw new PlanFailedException(ErrorCodes.QuoteExpired,
                    $"That quote expired; nothing was bought. {item} still costs {price} {currency}.",
                    new JsonObject { ["quote"] = QuoteNode(ctx.Desk.Issue(item, price, currency, balance, screen)) });
            default:
                throw ConfirmationRequired(ctx.Desk.Issue(item, price, currency, balance, screen));
        }
    }

    private static PlanFailedException ConfirmationRequired(Quote q) => new(ErrorCodes.ConfirmationRequired,
        $"{q.Item} costs {q.Price} {q.Currency} (you have {q.Balance}, after: {q.BalanceAfter}). Nothing bought. " +
        $"Call again with confirm: true and quoteId: {q.QuoteId} within {q.ExpiresInSec} s.",
        new JsonObject { ["quote"] = QuoteNode(q) });

    private static JsonNode QuoteNode(Quote q) => JsonSerializer.SerializeToNode(q, Wire.Options)!;

    private static double Balance(ProfileView? p, string currency) => currency switch
    {
        Currencies.MonkeyMoney => p?.MonkeyMoney ?? 0,
        Currencies.KnowledgePoints => p?.KnowledgePoints ?? 0,
        _ => p?.Xp ?? 0,
    };

    private static UiButton Button(PlanContext ctx, string path)
    {
        var ui = ctx.Observe(new LensSet(new[] { Lenses.Ui })).Ui;
        return ui?.Buttons.FirstOrDefault(b => b.Path == path)
               ?? throw Errors.Rejected(RejectionReasons.UiChanged, $"The button {path} is not on this Screen; the game's layout may have changed.",
                   new JsonObject { ["path"] = path });
    }

    // ---------------- defeat_continue ----------------

    private const string DefeatItem = "defeat_continue";

    private static PlanSpec DefeatContinue() => new("defeat_continue", PlanKind.Purchase, new[] { ScreenIds.Defeat },
        new[] { "lens.ui", "lens.profile", "prim.PressButton", CapabilityNames.DefeatContinue }, 30, Ex(), _ => DefeatContinueRun);

    private static IEnumerable<Step> DefeatContinueRun(PlanContext ctx)
    {
        var btn = Button(ctx, UiPaths.DefeatContinueButton);
        var price = UiPaths.ParsePrice(btn.Text)
                    ?? throw Errors.Rejected(RejectionReasons.UiChanged, "The continue button shows no price.");
        var balance = Balance(ctx.Observe(Lenses.Profile).Profile, Currencies.MonkeyMoney);
        if (!btn.Interactable)
            throw Errors.Rejected(balance < price ? RejectionReasons.CannotAfford : RejectionReasons.Other,
                "The game does not offer a continue now.", new JsonObject { ["price"] = price, ["have"] = balance });

        QuoteOrProceed(ctx, DefeatItem, price, Currencies.MonkeyMoney, balance, ScreenIds.Defeat);

        foreach (var s in MenuPlans.Press(ctx, UiPaths.DefeatContinueButton)) yield return s;
        var obs = new Ref<Observation>();
        foreach (var s in MenuPlans.WaitSettledOn(ctx, ScreenIds.InMatch, obs)) yield return s;
        var after = Balance(ctx.Observe(Lenses.Profile).Profile, Currencies.MonkeyMoney);
        yield return new Step.Done(new JsonObject
        {
            ["continued"] = true, ["spent"] = balance - after, ["balanceBefore"] = balance, ["balanceAfter"] = after,
            ["lives"] = obs.Value!.Board?.Lives,
        });
    }

    // ---------------- purchase ----------------

    private static PlanSpec Purchase() => new("purchase", PlanKind.Purchase, ScreenRoutes.MenuPlanScreens,
        new[] { "lens.ui", "lens.profile", "lens.names", "prim.OpenMenu", "prim.PressButton" }, 60,
        Ex(("item", new JsonObject { ["kind"] = "monkey_knowledge", ["id"] = "More Cash" })),
        r =>
        {
            var item = r.Object("item", required: true);
            var kind = item?.OneOf("kind", UiPaths.Shop.Keys.ToList(), required: true);
            var id = item?.String("id", required: true);
            // quantity is in the schema for Powers and packs, but must be 1 until a Purchase buys more
            // than one: PurchaseRun selects, quotes and presses buy once.
            if (item?.Int("quantity", min: 1, max: 100) is { } quantity && quantity != 1)
                item.Invalid("quantity", "must be 1: a Purchase buys one item until buying more is supported");
            return ctx => PurchaseRun(ctx, UiPaths.Shop[kind!], id!);
        });

    private static IEnumerable<Step> PurchaseRun(PlanContext ctx, ShopKind shop, string input)
    {
        ctx.Require(CapabilityNames.Shop(shop.Kind));
        foreach (var s in MenuPlans.RouteTo(ctx, shop.Screen)) yield return s;
        var names = ctx.Observe(new LensSet(new[] { Lenses.Names }, NamesKind: shop.NamesKind)).Names?.Entries ?? new NameEntry[0];
        var id = PlanContext.ResolveIn(shop.Kind, input, names);
        var display = names.First(n => n.Id == id).Display;

        foreach (var s in MenuPlans.Press(ctx, UiPaths.ShopItem(shop.Kind, id))) yield return s;
        var buy = Button(ctx, UiPaths.BuyButton(shop.Kind));
        var price = UiPaths.ParsePrice(buy.Text)
                    ?? throw Errors.Rejected(RejectionReasons.UiChanged, "The buy button shows no price.");
        var profile = ctx.Observe(Lenses.Profile).Profile;
        var balance = Balance(profile, shop.Currency);
        if (!buy.Interactable)
            throw Errors.Rejected(balance < price ? RejectionReasons.CannotAfford : RejectionReasons.Other,
                balance < price ? $"{display} costs {price} {shop.Currency}; you have {balance}." : $"The game does not sell {display} now (already owned or locked).",
                new JsonObject { ["price"] = price, ["have"] = balance });

        QuoteOrProceed(ctx, id, price, shop.Currency, balance, shop.Screen);

        ctx.ExpectPopup = true;
        foreach (var s in MenuPlans.Press(ctx, UiPaths.BuyButton(shop.Kind))) yield return s;
        var withPopup = new Ref<Observation>();
        foreach (var s in ctx.WaitFor(new LensSet(new[] { Lenses.Screen }), o => o.Screen.Popup is not null, withPopup, 60, "the game's confirmation"))
            yield return s;
        var popup = withPopup.Value!.Screen.Popup!;
        if (UiPaths.IsAccountDecision(popup)) throw Errors.UnexpectedPopup(popup);
        var text = NameResolver.Fold(popup.Title + " " + popup.Body);
        if (!text.Contains(NameResolver.Fold(display)) && !text.Contains(NameResolver.Fold(id)))
            throw Errors.Rejected(RejectionReasons.UiChanged,
                $"The game's popup does not name {display}; it was not pressed.",
                new JsonObject { ["title"] = popup.Title, ["body"] = popup.Body });
        var yes = UiPaths.ConfirmLabels.FirstOrDefault(l => popup.Buttons.Contains(l))
                  ?? throw Errors.Rejected(RejectionReasons.UiChanged, "The game's popup has no confirm button; it was not pressed.");
        foreach (var s in MenuPlans.Press(ctx, UiPaths.PopupButton(yes))) yield return s;

        var paid = new Ref<Observation>();
        foreach (var s in ctx.WaitFor(new LensSet(new[] { Lenses.Screen, Lenses.Profile }),
                     o => o.Screen.Popup is null && Balance(o.Profile, shop.Currency) <= balance - price, paid, 120, "the Purchase to land"))
            yield return s;
        ctx.ExpectPopup = false;
        var after = paid.Value!.Profile;
        var balanceAfter = Balance(after, shop.Currency);
        bool? owned = shop.Kind switch
        {
            PurchaseKinds.MonkeyKnowledge => after?.OwnedKnowledge.Contains(id),
            PurchaseKinds.Hero => after?.UnlockedHeroes.Contains(id),
            PurchaseKinds.TowerType => after?.UnlockedTowers.Contains(id),
            _ => null,
        };
        yield return new Step.Done(new JsonObject
        {
            ["item"] = id, ["kind"] = shop.Kind, ["spent"] = balance - balanceAfter, ["currency"] = shop.Currency,
            ["balanceBefore"] = balance, ["balanceAfter"] = balanceAfter, ["owned"] = owned,
        });
    }
}
