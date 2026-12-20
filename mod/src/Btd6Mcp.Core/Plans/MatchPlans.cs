using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Events;
using Btd6Mcp.Core.Helpers;
using static Btd6Mcp.Core.Plans.PlanCatalog;

namespace Btd6Mcp.Core.Plans;

/// <summary>Plans played inside a Match (design §3.1, §3.2).</summary>
internal static class MatchPlans
{
    private static readonly IReadOnlyList<string> InMatchOrEnded = new[] { ScreenIds.InMatch, ScreenIds.Victory, ScreenIds.Defeat };

    public static IEnumerable<PlanSpec> All() => new[]
    {
        CheckPlacement(), PlaceTower(), UpgradeTower(), SellTower(), SetTargeting(), UseAbility(), HeroPanel(),
        UsePower(), PlaceInsta(), PlayRound(), StartRound(), Await(), SetSpeed(), Capture(),
    };

    // ---------------- check_placement (Read) ----------------

    private static PlanSpec CheckPlacement() => new("check_placement", PlanKind.Read, InMatch,
        new[] { "lens.placement", "lens.names" }, 5,
        Ex(("towerType", "DartMonkey"), ("at", Pos(-40, 20))),
        r =>
        {
            var type = r.String("towerType", required: true);
            var at = r.Position("at", required: true);
            return ctx => CheckPlacementRun(ctx, type!, at!);
        }, stayOnRequiredScreen: true);

    private static IEnumerable<Step> CheckPlacementRun(PlanContext ctx, string input, WorldPosition at)
    {
        var type = ctx.ResolveName("tower_type", input);
        var p = Placement(ctx, type, at);
        var result = new JsonObject
        {
            ["towerType"] = type, ["at"] = Pos(at), ["canPlace"] = p.CanPlace, ["cost"] = p.Cost,
        };
        if (!p.CanPlace)
        {
            result["reason"] = p.Reason ?? RejectionReasons.InvalidPlacement;
            var nearest = new Ref<List<WorldPosition>>();
            foreach (var s in Nearest(ctx, type, at, nearest)) yield return s;
            result["nearest"] = Positions(nearest.Value!);
        }
        yield return new Step.Done(result);
    }

    private static PlacementView Placement(PlanContext ctx, string type, WorldPosition at) =>
        ctx.Observe(new LensSet(new[] { Lenses.Placement }, Placement: new PlacementQuery(type, at.X, at.Y))).Placement
        ?? new PlacementView(type, at, false, null, RejectionReasons.Other);

    /// <summary>The three nearest spots the game's own check accepts, at most 200 probes per frame.</summary>
    internal static IEnumerable<Step> Nearest(PlanContext ctx, string type, WorldPosition at, Ref<List<WorldPosition>> into, int count = 3)
    {
        var found = new List<WorldPosition>();
        var probes = 0;
        foreach (var c in PlacementAdvisor.Candidates(at))
        {
            if (probes > 0 && probes % PlacementAdvisor.ProbesPerFrame == 0) yield return Step.NextFrame;
            probes++;
            if (Placement(ctx, type, c).CanPlace)
            {
                found.Add(c);
                if (found.Count == count) break;
            }
        }
        into.Value = found;
    }

    // ---------------- place_tower ----------------

    private static PlanSpec PlaceTower() => new("place_tower", PlanKind.Action, InMatch,
        new[] { "lens.placement", "lens.names", "prim.Place" }, 5,
        Ex(("towerType", "DartMonkey"), ("at", Pos(-40, 20))),
        r =>
        {
            var type = r.String("towerType", required: true);
            var at = r.Position("at", required: true);
            return ctx => PlaceTowerRun(ctx, type!, at!);
        }, stayOnRequiredScreen: true);

    private static IEnumerable<Step> PlaceTowerRun(PlanContext ctx, string input, WorldPosition at)
    {
        var type = ctx.ResolveName("tower_type", input);
        var before = ctx.Board();
        var p = Placement(ctx, type, at);
        if (!p.CanPlace)
        {
            var reason = p.Reason ?? RejectionReasons.InvalidPlacement;
            var details = new JsonObject { ["price"] = p.Cost, ["have"] = before.Cash };
            if (reason == RejectionReasons.InvalidPlacement)
            {
                var near = new Ref<List<WorldPosition>>();
                foreach (var s in Nearest(ctx, type, at, near)) yield return s;
                details["nearest"] = Positions(near.Value!);
            }
            throw Errors.Rejected(reason, $"The game will not place {type} at ({at.X}, {at.Y}): {reason}.", details);
        }

        var receipt = new Ref<Receipt>();
        foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.Place(type, at)), receipt)) yield return s;
        if (receipt.Value!.Status == ReceiptStatus.Rejected)
        {
            var reason = receipt.Value.Reason ?? RejectionReasons.Other;
            var details = new JsonObject { ["price"] = p.Cost, ["have"] = before.Cash, ["raw"] = receipt.Value.Raw };
            if (reason == RejectionReasons.InvalidPlacement)
            {
                var near = new Ref<List<WorldPosition>>();
                foreach (var s in Nearest(ctx, type, at, near)) yield return s;
                details["nearest"] = Positions(near.Value!);
            }
            throw Errors.Rejected(reason, $"The game refused to place {type}: {reason}.", details);
        }

        var after = ctx.Board();
        var oldIds = before.Towers.Select(t => t.Id).ToHashSet();
        var id = receipt.Value.TowerId ?? after.Towers.Where(t => !oldIds.Contains(t.Id)).Select(t => (int?)t.Id).FirstOrDefault();
        yield return new Step.Done(new JsonObject
        {
            ["towerId"] = id, ["towerType"] = type, ["at"] = Pos(at), ["cost"] = before.Cash - after.Cash,
        });
    }

    // ---------------- upgrade_tower ----------------

    private static PlanSpec UpgradeTower() => new("upgrade_tower", PlanKind.Action, InMatch,
        new[] { "lens.tower", "prim.Upgrade" }, 10,
        Ex(("tower", 7), ("to", "0-0-2")),
        r =>
        {
            var id = r.Int("tower", required: true, min: 0);
            var to = r.String("to", required: true);
            if (to is not null && to != "paragon" && !UpgradePlanner.TryParse(to, out _))
                r.Invalid("to", "must be Tiers like \"0-0-2\" (each 0 to 5) or \"paragon\"");
            return ctx => to == "paragon" ? ParagonRun(ctx, id!.Value) : UpgradeRun(ctx, id!.Value, to!);
        }, stayOnRequiredScreen: true);

    private static IEnumerable<Step> UpgradeRun(PlanContext ctx, int id, string target)
    {
        var tower = ctx.Tower(id);
        if (UpgradePlanner.Plan(tower.Tiers, target) is UpgradePlan.Invalid bad)
            throw Errors.Rejected(RejectionReasons.TierBlocked, bad.Reason, new JsonObject { ["reachedTiers"] = tower.Tiers, ["spent"] = 0 });
        var steps = ((UpgradePlan.Steps)UpgradePlanner.Plan(tower.Tiers, target)).Paths;

        double spent = 0;
        foreach (var path in steps)
        {
            var d = ctx.Tower(id);
            var pv = d.Paths.First(x => x.Path == path);
            var cash = ctx.Board().Cash;
            if (!pv.Allowed)
            {
                var details = new JsonObject { ["price"] = pv.NextPrice, ["have"] = cash, ["reachedTiers"] = d.Tiers, ["spent"] = spent, ["path"] = path };
                if (pv.HeldBy is { } holder) details["heldBy"] = holder;
                throw Errors.Rejected(pv.Reason ?? RejectionReasons.Other,
                    pv.HeldBy is { } by
                        ? $"Stopped at {d.Tiers}: {TierFiveRule.Taken(pv.NextName ?? $"{PathName(path)} Tier 5", TowerTypeName(ctx, d.Type), by)}."
                        : $"Stopped at {d.Tiers}: the next {PathName(path)} Tier is not available ({pv.Reason}).",
                    details);
            }
            var receipt = new Ref<Receipt>();
            foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.Upgrade(id, path)), receipt)) yield return s;
            if (receipt.Value!.Status == ReceiptStatus.Rejected)
                throw Errors.Rejected(receipt.Value.Reason ?? RejectionReasons.Other,
                    $"Stopped at {d.Tiers}: the game refused the {PathName(path)} upgrade ({receipt.Value.Reason}).",
                    new JsonObject { ["price"] = pv.NextPrice, ["have"] = cash, ["reachedTiers"] = d.Tiers, ["spent"] = spent, ["path"] = path, ["raw"] = receipt.Value.Raw });
            spent += cash - ctx.Board().Cash;
        }
        var final = ctx.Tower(id);
        yield return new Step.Done(new JsonObject { ["tower"] = id, ["tiers"] = final.Tiers, ["spent"] = spent });
    }

    private static IEnumerable<Step> ParagonRun(PlanContext ctx, int id)
    {
        var d = ctx.Tower(id);
        var cash = ctx.Board().Cash;
        if (d.Paragon is not { Available: true } pg)
            throw Errors.Rejected(d.Paragon?.Reason ?? RejectionReasons.TierBlocked, "This Tower cannot become a Paragon now.",
                new JsonObject { ["price"] = d.Paragon?.Price, ["have"] = cash, ["reachedTiers"] = d.Tiers });
        var receipt = new Ref<Receipt>();
        foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.UpgradeParagon(id)), receipt)) yield return s;
        if (receipt.Value!.Status == ReceiptStatus.Rejected)
            throw Errors.Rejected(receipt.Value.Reason ?? RejectionReasons.Other, "The game refused the Paragon.",
                new JsonObject { ["price"] = pg.Price, ["have"] = cash, ["reachedTiers"] = d.Tiers, ["raw"] = receipt.Value.Raw });
        var newId = receipt.Value.TowerId ?? id;
        var after = ctx.Tower(newId);
        yield return new Step.Done(new JsonObject
        {
            ["tower"] = newId, ["tiers"] = "paragon", ["degree"] = after.Paragon?.Degree, ["spent"] = cash - ctx.Board().Cash,
        });
    }

    /// <summary>A Tower Type's display name from the tower_types lens, else its id.</summary>
    private static string TowerTypeName(PlanContext ctx, string type) =>
        (ctx.World.Probe().IsOk("lens." + Lenses.TowerTypes)
            ? ctx.Observe(Lenses.TowerTypes).TowerTypes?.FirstOrDefault(t => t.Id == type)?.Name
            : null) ?? type;

    private static string PathName(int p) => p switch { 0 => "top", 1 => "middle", _ => "bottom" };

    // ---------------- sell_tower ----------------

    private static PlanSpec SellTower() => new("sell_tower", PlanKind.Action, InMatch,
        new[] { "lens.tower", "prim.Sell" }, 5,
        Ex(("tower", 7)),
        r =>
        {
            var id = r.Int("tower", required: true, min: 0);
            return ctx => SellRun(ctx, id!.Value);
        }, stayOnRequiredScreen: true);

    private static IEnumerable<Step> SellRun(PlanContext ctx, int id)
    {
        var d = ctx.Tower(id);
        var cash = ctx.Board().Cash;
        var receipt = new Ref<Receipt>();
        foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.Sell(id)), receipt)) yield return s;
        if (receipt.Value!.Status == ReceiptStatus.Rejected)
            throw Errors.Rejected(receipt.Value.Reason ?? RejectionReasons.Other, "The game refused to sell.", new JsonObject { ["raw"] = receipt.Value.Raw });
        yield return new Step.Done(new JsonObject
        {
            ["tower"] = id, ["towerType"] = d.Type, ["tiers"] = d.Tiers, ["refund"] = ctx.Board().Cash - cash,
        });
    }

    // ---------------- set_targeting ----------------

    private static PlanSpec SetTargeting() => new("set_targeting", PlanKind.Action, InMatch,
        new[] { "lens.tower", "prim.SetTargeting" }, 5,
        Ex(("tower", 7), ("targeting", "Strong")),
        r =>
        {
            var id = r.Int("tower", required: true, min: 0);
            var targeting = r.String("targeting");
            var at = r.Position("at");
            if (targeting is null && at is null && !r.Has("targeting") && !r.Has("at"))
                r.Invalid("targeting", "give targeting, at, or both");
            return ctx => SetTargetingRun(ctx, id!.Value, targeting, at);
        }, stayOnRequiredScreen: true);

    private static IEnumerable<Step> SetTargetingRun(PlanContext ctx, int id, string? input, WorldPosition? at)
    {
        var d = ctx.Tower(id);
        var receipt = new Ref<Receipt>();
        if (input is not null)
        {
            var t = PlanContext.ResolveIn("targeting", input, d.TargetingOptions.Select(o => new NameEntry(o, o)).ToList());
            foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.SetTargeting(id, t)), receipt)) yield return s;
            if (receipt.Value!.Status == ReceiptStatus.Rejected)
                throw Errors.Rejected(receipt.Value.Reason ?? RejectionReasons.Other, "The game refused the Targeting.");
        }
        if (at is not null)
        {
            if (!d.CanTargetPoint)
                throw Errors.Rejected(RejectionReasons.Other, $"{d.Type} does not take a target point.");
            foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.SetTargetPoint(id, at)), receipt)) yield return s;
            if (receipt.Value!.Status == ReceiptStatus.Rejected)
                throw Errors.Rejected(receipt.Value.Reason ?? RejectionReasons.Other, "The game refused the target point.");
        }
        var final = ctx.Tower(id);
        var result = new JsonObject { ["tower"] = id, ["targeting"] = final.Targeting };
        if (at is not null) result["at"] = Pos(at);
        yield return new Step.Done(result);
    }

    // ---------------- use_ability ----------------

    private static PlanSpec UseAbility() => new("use_ability", PlanKind.Action, InMatch,
        new[] { "lens.tower" }, 5,
        Ex(("tower", 7)),
        r =>
        {
            var id = r.Int("tower", required: true, min: 0);
            var ability = r.String("ability");
            var onTower = r.Int("onTower", min: 0);
            var at = r.Position("at");
            return ctx => UseAbilityRun(ctx, id!.Value, ability, onTower, at);
        }, stayOnRequiredScreen: true);

    private static IEnumerable<Step> UseAbilityRun(PlanContext ctx, int id, string? input, int? onTower, WorldPosition? at)
    {
        var d = ctx.Tower(id);
        if (d.Abilities.Count == 0) throw Errors.Rejected(RejectionReasons.NotReady, $"Tower {id} has no Abilities.");
        AbilityView a;
        if (input is not null)
        {
            var aid = PlanContext.ResolveIn("ability", input, d.Abilities.Select(x => new NameEntry(x.Id, x.Name)).ToList());
            a = d.Abilities.First(x => x.Id == aid);
        }
        else if (d.Abilities.Count == 1) a = d.Abilities[0];
        else throw Errors.UnknownName("ability", "", d.Abilities.Select(x => x.Id));

        if (!a.Ready)
            throw Errors.Rejected(RejectionReasons.NotReady, $"{a.Name} is cooling down ({a.CooldownRemainingSec:0.#} s).",
                new JsonObject { ["cooldownRemainingSec"] = a.CooldownRemainingSec });

        var receipt = new Ref<Receipt>();
        if (a.Target == AbilityTargets.None)
        {
            if (at is not null || onTower is not null)
                throw Errors.RefusedByMod(RejectionReasons.Other, $"{a.Name} takes no target.");
            ctx.Require(CapabilityNames.Prim(nameof(Primitive.ActivateAbility)));
            foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.ActivateAbility(id, a.Id)), receipt)) yield return s;
            if (receipt.Value!.Status == ReceiptStatus.Rejected)
                throw Errors.Rejected(receipt.Value.Reason ?? RejectionReasons.Other, $"The game refused {a.Name}.");
            yield return new Step.Done(new JsonObject { ["tower"] = id, ["ability"] = a.Id, ["name"] = a.Name });
            yield break;
        }

        if (a.Target == AbilityTargets.Other)
            throw new PlanFailedException(UnsupportedTarget(a, ctx.World.Probe()));
        RequireTarget(ctx, a);
        CheckTargetArgs(a, id, onTower, at);
        // A click on a Tower that is not on the board would land on nothing: refused before the press.
        if (onTower is int named && ctx.Board().Towers.All(t => t.Id != named))
            throw Errors.RefusedByMod(RejectionReasons.InvalidTarget, $"There is no Tower #{named} to use {a.Name} on.", TargetRefusalDetails(id, a));
        foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.PrimeAbility(id, a.Id, a.Target)), receipt)) yield return s;
        if (receipt.Value!.Status == ReceiptStatus.Rejected)
            throw Errors.Rejected(receipt.Value.Reason ?? RejectionReasons.Other, $"The game refused to press {a.Name}.");
        // The player's pick of the target (for Redeploy the Tower, then the drop point); the game
        // decides whether it is a valid one.
        // Long enough for GameWorld's own waits: the Ability's activation, and for Darkshift its move.
        foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.Commit(at ?? new WorldPosition(0, 0), onTower)), receipt, CommitFrames)) yield return s;
        if (receipt.Value!.Status == ReceiptStatus.Rejected)
            throw Errors.Rejected(receipt.Value.Reason ?? RejectionReasons.InvalidTarget,
                $"The game refused {a.Name} " + Aim(onTower, at) + ".", TargetRefusalDetails(id, a, receipt.Value.Raw));
        ctx.PrimeClosed();

        var result = new JsonObject { ["tower"] = id, ["ability"] = a.Id, ["name"] = a.Name };
        // Only what the game itself reports as the target: never what was asked for, echoed. When
        // the game's record of a target it takes could not be read, readBack: false says so.
        var readBack = true;
        if (receipt.Value.TowerId is int target) result["onTower"] = target;
        else if (a.Target is AbilityTargets.Tower or AbilityTargets.TowerThenPosition) readBack = false;
        if (a.Target == AbilityTargets.Tower)
        {
            // The click's spot, when the Tower was picked by position.
            if (at is not null) result["at"] = Pos(at);
        }
        else if (receipt.Value.At is { } recorded) result["at"] = Pos(recorded);
        else readBack = false;
        if (!readBack) result["readBack"] = false;
        yield return new Step.Done(result);
    }

    /// <summary>How many frames use_ability waits for the pick's receipt.</summary>
    private const int CommitFrames = 150;

    /// <summary>The wait on a Power prime: past <see cref="PowerInputs.PrimeFrames"/>, after which GameWorld refuses it.</summary>
    private const int PowerPrimeFrames = PowerInputs.PrimeFrames + 10;

    /// <summary>
    /// Fails <c>unsupported</c> when the capability of the Ability's input class is degraded, before
    /// anything is pressed. <c>details.unproven: true</c> marks a class that is built but has not
    /// run live (<see cref="AbilityInputs.Unproven"/>): nothing is broken. Without it, the game
    /// build broke what the class needs.
    /// </summary>
    private static void RequireTarget(PlanContext ctx, AbilityView a)
    {
        var capability = AbilityInputs.CapabilityOf(a.InputMode);
        var caps = ctx.World.Probe();
        if (caps.IsOk(capability)) return;
        var error = Errors.Unsupported(capability, caps);
        var details = (JsonObject)error.Details!;
        details["inputMode"] = a.InputMode;
        if (AbilityInputs.IsUnprovenOnly(capability, caps))
        {
            details["unproven"] = true;
            error = error with { Message = $"use_ability cannot use {a.Name} yet ({a.InputMode}): {details["reason"]}." };
        }
        throw new PlanFailedException(error);
    }

    /// <summary>
    /// The arguments an Ability Target takes, checked against what the tower lens reported before
    /// anything is pressed: a Tower takes <c>onTower</c> or <c>at</c> on it, a position takes
    /// <c>at</c>, and a Tower then a position takes both.
    /// </summary>
    private static void CheckTargetArgs(AbilityView a, int id, int? onTower, WorldPosition? at)
    {
        switch (a.Target)
        {
            case AbilityTargets.Position when onTower is not null || at is null:
                throw Errors.RefusedByMod(RejectionReasons.Other, $"{a.Name} needs a position: pass at.", TargetRefusalDetails(id, a));
            case AbilityTargets.Tower when onTower is not null && at is not null:
                throw Errors.RefusedByMod(RejectionReasons.Other, $"{a.Name} takes one Tower: pass onTower or at, not both.", TargetRefusalDetails(id, a));
            case AbilityTargets.Tower when onTower is null && at is null:
                throw Errors.RefusedByMod(RejectionReasons.Other, $"{a.Name} needs a Tower: pass onTower" + (ValidList(a) is { Length: > 0 } v ? $" (valid: {v})" : "") + ".", TargetRefusalDetails(id, a));
            case AbilityTargets.TowerThenPosition when onTower is null || at is null:
                throw Errors.RefusedByMod(RejectionReasons.Other,
                    $"{a.Name} needs a Tower then a position: pass onTower (the Tower to move" + (ValidList(a) is { Length: > 0 } v2 ? $", one of {v2}" : "") + ") and at (where to put it).",
                    TargetRefusalDetails(id, a));
        }
    }

    /// <summary>The valid target Tower Ids the tower lens listed, as "#1, #2"; empty when it listed none.</summary>
    private static string ValidList(AbilityView a) =>
        a.ValidTargets is { Count: > 0 } v ? string.Join(", ", v.Select(t => "#" + t)) : "";

    private static string Aim(int? onTower, WorldPosition? at) => (onTower, at) switch
    {
        (int t, { } p) => $"on Tower #{t} to {Show(p)}",
        (int t, null) => $"on Tower #{t}",
        (null, { } p) => $"at {Show(p)}",
        _ => "",
    };

    /// <summary>
    /// An Ability whose Ability Target <c>use_ability</c> cannot drive: named, with the game's own
    /// input class and why (research 09), under <c>prim.PrimeAbility.other</c>.
    /// </summary>
    private static ErrorBody UnsupportedTarget(AbilityView a, Capabilities caps)
    {
        var why = AbilityInputs.WhyUnsupported(a.InputMode, a.Target, caps) ?? AbilityInputs.UnknownClass;
        var capability = CapabilityNames.PrimeAbility(AbilityTargets.Other);
        return new ErrorBody(ErrorCodes.Unsupported,
            $"use_ability cannot use {a.Name}" + (a.InputMode is { } m ? $" ({m})" : "") + $": {why}.", false,
            new JsonObject { ["capability"] = capability, ["reason"] = why, ["ability"] = a.Id, ["inputMode"] = a.InputMode });
    }

    /// <summary>The Tower whose Ability it is, and <c>validTargets</c> when the tower lens listed them, for the caller's next try.</summary>
    private static JsonObject TargetRefusalDetails(int tower, AbilityView a, string? raw = null)
    {
        var details = new JsonObject { ["tower"] = tower };
        if (raw is not null) details["raw"] = raw;
        if (a.ValidTargets is { } v)
        {
            var ids = new JsonArray();
            foreach (var t in v) ids.Add(t);
            details["validTargets"] = ids;
        }
        return details;
    }

    private static string Show(WorldPosition p) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"({p.X:0.##}, {p.Y:0.##})");

    // ---------------- hero_panel ----------------

    private static PlanSpec HeroPanel() => new("hero_panel", PlanKind.Action, InMatch,
        new[] { "lens.hero", "prim.PanelControl" }, 5,
        Ex(("control", "Stance")),
        r =>
        {
            var control = r.String("control", required: true);
            var item = r.String("item");
            var at = r.Position("at");
            var onTower = r.Int("onTower", min: 0);
            return ctx => HeroPanelRun(ctx, item ?? control!, at, onTower);
        }, stayOnRequiredScreen: true);

    private static IEnumerable<Step> HeroPanelRun(PlanContext ctx, string input, WorldPosition? at, int? onTower)
    {
        var hero = ctx.Observe(Lenses.Hero).Hero;
        if (hero?.TowerId is not { } heroTower)
            throw Errors.Rejected(RejectionReasons.Other, "No Hero is placed in this Match.");
        var panel = hero.Panel ?? Array.Empty<HeroPanelControl>();
        var cid = PlanContext.ResolveIn("hero_panel_control", input, panel.Select(c => new NameEntry(c.Id, c.Label)).ToList());
        var c = panel.First(x => x.Id == cid);
        if (!c.Available)
            throw Errors.Rejected(c.Reason ?? RejectionReasons.NotReady, $"{c.Label} is not available now.", new JsonObject { ["price"] = c.Price });

        var receipt = new Ref<Receipt>();
        if (c.Kind == HeroPanelKinds.ShopItem)
        {
            ctx.Require(CapabilityNames.Prime(PrimeKinds.ShopItem));
            if (at is null) throw Errors.Rejected(RejectionReasons.Other, $"{c.Label} is placed on the board: pass at.");
            foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.Prime(PrimeKinds.ShopItem, HeroPanelIds.ItemOf(c.Id))), receipt)) yield return s;
            if (receipt.Value!.Status == ReceiptStatus.Rejected)
                throw Errors.Rejected(receipt.Value.Reason ?? RejectionReasons.Other, $"The game refused {c.Label}.");
            foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.Commit(at, onTower)), receipt)) yield return s;
            if (receipt.Value!.Status == ReceiptStatus.Rejected)
                throw Errors.Rejected(receipt.Value.Reason ?? RejectionReasons.InvalidPlacement, $"The game refused to put {c.Label} there.");
            ctx.PrimeClosed();
        }
        else
        {
            foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.PanelControl(heroTower, c.Id, at)), receipt)) yield return s;
            if (receipt.Value!.Status == ReceiptStatus.Rejected)
                throw Errors.Rejected(receipt.Value.Reason ?? RejectionReasons.Other, $"The game refused {c.Label}.");
        }
        yield return new Step.Done(new JsonObject { ["control"] = c.Id, ["kind"] = c.Kind, ["price"] = c.Price });
    }

    // ---------------- use_power / place_insta (prime then commit) ----------------

    private static PlanSpec UsePower() => new("use_power", PlanKind.Action, InMatch,
        new[] { "lens.inventory", "lens.names", "prim.Prime.power", "prim.Commit" }, 5,
        Ex(("power", "RoadSpikes"), ("at", Pos(-80, 0))),
        r =>
        {
            var power = r.String("power", required: true);
            var at = r.Position("at");
            return ctx => UsePowerRun(ctx, power!, at);
        }, stayOnRequiredScreen: true);

    /// <summary>
    /// A Power used the way the game's own UI uses it (research 10): the prime through its own
    /// Power button, then the player's click, which the game commits the way the Power's input
    /// class needs (<see cref="PowerInputs"/>). The game decides whether to use it, and whether
    /// to take it off the Profile: the result says what it did (<c>consumed</c>), never what was asked.
    /// </summary>
    private static IEnumerable<Step> UsePowerRun(PlanContext ctx, string input, WorldPosition? at)
    {
        var id = ctx.ResolveName("power", input);
        var cls = PowerInputs.ClassOf(id);
        RequirePowerInput(ctx, id, cls);
        CheckPowerArgs(id, cls, at);
        var before = Owned(ctx, id);
        if (before <= 0) throw Errors.Rejected(RejectionReasons.NoneOwned, $"No {id} is owned.", new JsonObject { ["owned"] = 0 });

        var receipt = new Ref<Receipt>();
        // Longer than GameWorld's own wait for the game's power mode, so a prime that does not take
        // is refused (ui_changed) rather than timed out.
        foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.Prime(PrimeKinds.Power, id)), receipt, PowerPrimeFrames)) yield return s;
        if (receipt.Value!.Status == ReceiptStatus.Rejected)
            throw Errors.Rejected(receipt.Value.Reason ?? RejectionReasons.Other,
                $"The game did not prime {id}" + (receipt.Value.Raw is { } why ? $": {why}" : "") + ". Nothing was used.",
                new JsonObject { ["power"] = id, ["input"] = cls, ["raw"] = receipt.Value.Raw });
        // The player's click. An instant Power ignores where it lands (research 10 §2.2).
        foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.Commit(at ?? new WorldPosition(0, 0))), receipt, CommitFrames)) yield return s;
        if (receipt.Value!.Status == ReceiptStatus.Rejected)
        {
            // The runner closes the prime the game kept open. Whether anything was used is read, not assumed:
            // an unchanged Profile proves it only where the game refused the point or its mode; in
            // a mode that does not spend the Profile (research 10 §2.4) any other refusal may hide a use.
            var left = Owned(ctx, id);
            var reason = receipt.Value.Reason ?? RejectionReasons.Other;
            var surelyUnused = reason is RejectionReasons.InvalidPlacement or RejectionReasons.UiChanged or RejectionReasons.NoneOwned;
            throw Errors.Rejected(reason,
                $"The game refused {id}" + (at is not null ? $" at {Show(at)}" : "") + (receipt.Value.Raw is { } why ? $": {why}" : "")
                + (left != before ? $". The Profile went from {before} to {left}."
                    : surelyUnused ? ". Nothing was used." : $". The Profile still has {left}."),
                new JsonObject { ["power"] = id, ["input"] = cls, ["raw"] = receipt.Value.Raw, ["ownedBefore"] = before, ["ownedAfter"] = left });
        }
        ctx.PrimeClosed();

        var after = Owned(ctx, id);
        // The game takes a Power off the Profile in its own success handler, and may not in a mode
        // that does not spend the Profile (research 10 §2.4): one or none is reported, more is not hidden.
        if (before - after is not (0 or 1))
            throw Errors.Rejected(RejectionReasons.Other, $"The game used {id} but the Profile went from {before} to {after}, not down by one.",
                new JsonObject { ["power"] = id, ["ownedBefore"] = before, ["ownedAfter"] = after });
        var result = new JsonObject { ["power"] = id, ["input"] = cls, ["used"] = 1, ["consumed"] = before - after, ["remaining"] = after };
        // Only what the game itself reports as where it went: never the point asked for, echoed.
        if (cls == PowerInputClasses.Placement)
        {
            if (receipt.Value.TowerId is int tower) result["towerId"] = tower;
            if (receipt.Value.At is { } placedAt) result["at"] = Pos(placedAt);
            if (receipt.Value.TowerId is null || receipt.Value.At is null) result["readBack"] = false;
        }
        else if (cls == PowerInputClasses.Track)
        {
            if (receipt.Value.At is { } put) result["at"] = Pos(put);
            else result["readBack"] = false;
        }
        yield return new Step.Done(result);
    }

    /// <summary>
    /// Fails <c>unsupported</c> before anything is pressed when the capability of the Power's input
    /// class is degraded; <c>details.unproven: true</c> marks a class built but not yet run live
    /// (<see cref="PowerInputs.Unproven"/>).
    /// </summary>
    private static void RequirePowerInput(PlanContext ctx, string id, string inputClass)
    {
        var capability = PowerInputs.CapabilityOf(inputClass);
        var caps = ctx.World.Probe();
        if (inputClass == PowerInputClasses.Other)
            throw new PlanFailedException(new ErrorBody(ErrorCodes.Unsupported,
                $"use_power cannot use {id}: {PowerInputs.UnknownClass}.", false,
                new JsonObject { ["capability"] = capability, ["reason"] = PowerInputs.UnknownClass, ["power"] = id, ["input"] = inputClass }));
        if (caps.IsOk(capability)) return;
        var error = Errors.Unsupported(capability, caps);
        var details = (JsonObject)error.Details!;
        details["power"] = id;
        details["input"] = inputClass;
        if (PowerInputs.IsUnprovenOnly(capability, caps))
        {
            details["unproven"] = true;
            error = error with { Message = $"use_power cannot use {id} yet ({inputClass}): {details["reason"]}." };
        }
        throw new PlanFailedException(error);
    }

    /// <summary>The arguments a Power's input class takes, checked before anything is pressed.</summary>
    private static void CheckPowerArgs(string id, string inputClass, WorldPosition? at)
    {
        var details = new JsonObject { ["power"] = id, ["input"] = inputClass };
        if (inputClass == PowerInputClasses.Instant && at is not null)
            throw Errors.RefusedByMod(RejectionReasons.Other, $"{id} takes no position: the game uses it wherever the click lands. Leave out at.", details);
        if (inputClass == PowerInputClasses.Track && at is null)
            throw Errors.RefusedByMod(RejectionReasons.Other, $"{id} goes on the Track: pass at, a point on the Track.", details);
        if (inputClass == PowerInputClasses.Placement && at is null)
            throw Errors.RefusedByMod(RejectionReasons.Other, $"{id} is placed like a Tower: pass at, where it should stand.", details);
    }

    private static int Owned(PlanContext ctx, string power) =>
        ctx.Observe(Lenses.Inventory).Inventory?.Powers.FirstOrDefault(p => p.Id == power)?.Count ?? 0;

    /// <summary>Exactly one owned item must be gone; anything else is reported, never hidden.</summary>
    private static void CheckConsumedOne(string item, int before, int after)
    {
        if (before - after == 1) return;
        throw Errors.Rejected(RejectionReasons.Other,
            before == after ? $"The game accepted {item} but consumed nothing." : $"The game consumed {before - after} of {item}, not one.",
            new JsonObject { ["ownedBefore"] = before, ["ownedAfter"] = after });
    }

    private static PlanSpec PlaceInsta() => new("place_insta", PlanKind.Action, InMatch,
        new[] { "lens.inventory", "lens.names", "prim.Prime.insta", "prim.Commit" }, 5,
        Ex(("towerType", "DartMonkey"), ("tiers", "2-0-0"), ("at", Pos(-40, 20))),
        r =>
        {
            var type = r.String("towerType", required: true);
            var tiers = r.String("tiers", required: true);
            if (tiers is not null && !UpgradePlanner.TryParse(tiers, out _)) r.Invalid("tiers", "must be Tiers like \"2-0-0\"");
            var at = r.Position("at", required: true);
            return ctx => PlaceInstaRun(ctx, type!, tiers!, at!);
        }, stayOnRequiredScreen: true);

    private static IEnumerable<Step> PlaceInstaRun(PlanContext ctx, string input, string tiers, WorldPosition at)
    {
        var type = ctx.ResolveName("tower_type", input);
        int OwnedInsta() => ctx.Observe(Lenses.Inventory).Inventory?.InstaMonkeys
            .FirstOrDefault(i => i.TowerType == type && i.Tiers == tiers)?.Count ?? 0;
        var before = OwnedInsta();
        if (before <= 0)
            throw Errors.Rejected(RejectionReasons.NoneOwned, $"No {tiers} {type} Insta Monkey is owned.", new JsonObject { ["owned"] = 0 });
        var ids = ctx.Board().Towers.Select(t => t.Id).ToHashSet();

        var receipt = new Ref<Receipt>();
        foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.Prime(PrimeKinds.Insta, $"{type}:{tiers}")), receipt)) yield return s;
        if (receipt.Value!.Status == ReceiptStatus.Rejected)
            throw Errors.Rejected(receipt.Value.Reason ?? RejectionReasons.Other, "The game refused to prime the Insta Monkey.");
        foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.Commit(at)), receipt)) yield return s;
        if (receipt.Value!.Status == ReceiptStatus.Rejected)
        {
            var reason = receipt.Value.Reason ?? RejectionReasons.InvalidPlacement;
            var details = new JsonObject();
            if (reason == RejectionReasons.InvalidPlacement)
            {
                var near = new Ref<List<WorldPosition>>();
                foreach (var s in Nearest(ctx, type, at, near)) yield return s;
                details["nearest"] = Positions(near.Value!);
            }
            throw Errors.Rejected(reason, "The game refused to place the Insta Monkey there; nothing was used.", details);
        }
        ctx.PrimeClosed();

        var after = OwnedInsta();
        CheckConsumedOne($"{tiers} {type}", before, after);
        var newId = receipt.Value.TowerId ?? ctx.Board().Towers.Where(t => !ids.Contains(t.Id)).Select(t => (int?)t.Id).FirstOrDefault();
        yield return new Step.Done(new JsonObject
        {
            ["towerId"] = newId, ["towerType"] = type, ["tiers"] = tiers, ["at"] = Pos(at), ["remaining"] = after,
        });
    }

    // ---------------- play_round / start_round / await ----------------

    private static PlanSpec PlayRound() => new("play_round", PlanKind.Action, InMatch,
        new[] { "lens.board", "prim.StartRound" }, 600,
        Ex(),
        r =>
        {
            var ff = r.Bool("fastForward");
            return ctx => PlayRoundRun(ctx, ff);
        }, maxTimeoutSec: 3600);

    private static IEnumerable<Step> PlayRoundRun(PlanContext ctx, bool? fastForward)
    {
        var obs = ctx.Observe(Lenses.Screen, Lenses.Board);
        var board = obs.Board ?? throw Errors.WrongScreen(InMatch, obs.Screen.Id, null);
        if (obs.Screen.Phase == MatchPhases.RoundRunning)
            throw Errors.Rejected(RejectionReasons.NotReady, $"Round {board.Round} is already running; wait for it with await.");

        var since = ctx.Journal.Seq; // before StartRound, so a fast Round cannot end unseen
        var receipt = new Ref<Receipt>();
        if (fastForward is { } ff)
            foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.SetFastForward(ff)), receipt)) yield return s;
        foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.StartRound()), receipt)) yield return s;
        if (receipt.Value!.Status == ReceiptStatus.Rejected)
            throw Errors.Rejected(receipt.Value.Reason ?? RejectionReasons.Other, "The game did not start the Round.");

        var round = board.Round;
        yield return new Step.Progress(new JsonObject { ["round"] = round, ["livesLost"] = 0 });
        for (var frame = 1; ; frame++)
        {
            // The game ends the last Round and then declares victory in the same frame: the Match end wins.
            foreach (var e in MatchEndFirst(ctx.Journal.Since(since)))
            {
                var ended = e.Kind switch
                {
                    GameEvents.Victory => "victory",
                    GameEvents.Defeat => "defeat",
                    GameEvents.RoundEnded when e.Round == round => "round_end",
                    _ => null,
                };
                if (ended is null) continue;
                var after = ctx.World.Observe(new LensSet(new[] { Lenses.Board })).Board;
                yield return new Step.Done(new JsonObject
                {
                    ["round"] = round, ["ended"] = ended,
                    ["livesLost"] = board.Lives - (after?.Lives ?? 0),
                    ["cashBefore"] = board.Cash, ["cashAfter"] = after?.Cash,
                    ["cashEarned"] = after is null ? null : after.Cash - board.Cash,
                });
                yield break;
            }
            if (frame % 30 == 0)
            {
                var now = ctx.World.Observe(new LensSet(new[] { Lenses.Board })).Board;
                yield return new Step.Progress(new JsonObject { ["round"] = round, ["livesLost"] = board.Lives - (now?.Lives ?? board.Lives) });
            }
            yield return Step.NextFrame;
        }
    }

    private static IEnumerable<GameEvent> MatchEndFirst(IReadOnlyList<GameEvent> events) =>
        events.Where(e => e.Kind is GameEvents.Victory or GameEvents.Defeat)
              .Concat(events.Where(e => e.Kind is not (GameEvents.Victory or GameEvents.Defeat)));

    private static PlanSpec StartRound() => new("start_round", PlanKind.Action, InMatch,
        new[] { "prim.StartRound" }, 5, Ex(), _ => StartRoundRun, stayOnRequiredScreen: true);

    private static IEnumerable<Step> StartRoundRun(PlanContext ctx)
    {
        var obs = ctx.Observe(Lenses.Screen, Lenses.Board);
        if (obs.Screen.Phase == MatchPhases.RoundRunning)
            throw Errors.Rejected(RejectionReasons.NotReady, $"Round {obs.Board?.Round} is already running.");
        var receipt = new Ref<Receipt>();
        foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.StartRound()), receipt)) yield return s;
        if (receipt.Value!.Status == ReceiptStatus.Rejected)
            throw Errors.Rejected(receipt.Value.Reason ?? RejectionReasons.Other, "The game did not start the Round.");
        yield return new Step.Done(new JsonObject { ["round"] = obs.Board?.Round, ["started"] = true });
    }

    private static readonly string[] Untils = { "round_end", "match_end", "round" };

    private static PlanSpec Await() => new("await", PlanKind.Wait, InMatchOrEnded,
        new[] { "lens.board" }, 600,
        Ex(("until", "round_end")),
        r =>
        {
            var until = r.OneOf("until", Untils, fallback: "round_end")!;
            var round = r.Int("round", min: 1);
            if (until == "round" && round is null && !r.Has("round")) r.Invalid("round", "required when until is \"round\"");
            var since = r.Number("sinceSeq", min: 0);
            return ctx => AwaitRun(ctx, until, round, since is null ? null : (long)since.Value);
        }, maxTimeoutSec: 900);

    private static IEnumerable<Step> AwaitRun(PlanContext ctx, string until, int? round, long? sinceSeq)
    {
        var since = sinceSeq ?? ctx.StartSeq;
        var first = ctx.Observe(Lenses.Screen, Lenses.Board);
        if (first.Screen.Id is ScreenIds.Victory or ScreenIds.Defeat)
        {
            yield return new Step.Done(new JsonObject { ["ended"] = first.Screen.Id, ["round"] = first.Board?.Round });
            yield break;
        }
        for (var frame = 0; ; frame++)
        {
            foreach (var e in MatchEndFirst(ctx.Journal.Since(since)))
            {
                string? ended = e.Kind switch
                {
                    GameEvents.Victory => "victory",
                    GameEvents.Defeat => "defeat",
                    GameEvents.RoundEnded when until == "round_end" => "round_end",
                    GameEvents.RoundStarted when until == "round" && e.Round >= round => "round",
                    _ => null,
                };
                if (ended is null) continue;
                yield return new Step.Done(new JsonObject { ["ended"] = ended, ["round"] = e.Round, ["seq"] = e.Seq });
                yield break;
            }
            if (frame == 0 && until == "round_end" && first.Screen.Phase == MatchPhases.BetweenRounds)
            {
                // Nothing to wait for: the Round already ended (possibly before this wait was
                // registered, live 58.2) or none was started. Report the last finished Round.
                var last = first.Board?.Round is int next ? next - 1 : (int?)null;
                yield return new Step.Done(new JsonObject { ["ended"] = "no_round_running", ["round"] = last });
                yield break;
            }
            if (frame % 30 == 0)
            {
                var obs = ctx.World.Observe(new LensSet(new[] { Lenses.Screen, Lenses.Board }));
                if (until == "round" && obs.Board is { } b
                    && (b.Round > round || (b.Round == round && obs.Screen.Phase == MatchPhases.RoundRunning)))
                {
                    yield return new Step.Done(new JsonObject { ["ended"] = "round", ["round"] = b.Round });
                    yield break;
                }
                if (frame > 0) yield return new Step.Progress(new JsonObject { ["round"] = obs.Board?.Round, ["lives"] = obs.Board?.Lives });
            }
            yield return Step.NextFrame;
        }
    }

    // ---------------- set_speed ----------------

    private static PlanSpec SetSpeed() => new("set_speed", PlanKind.Action, InMatch,
        new[] { "prim.SetFastForward", "prim.SetAutoStart" }, 5,
        Ex(("fastForward", true)),
        r =>
        {
            var ff = r.Bool("fastForward");
            var auto = r.Bool("autoStart");
            if (ff is null && auto is null && !r.Has("fastForward") && !r.Has("autoStart"))
                r.Invalid("fastForward", "give fastForward, autoStart, or both");
            return ctx => SetSpeedRun(ctx, ff, auto);
        }, stayOnRequiredScreen: true);

    private static IEnumerable<Step> SetSpeedRun(PlanContext ctx, bool? ff, bool? auto)
    {
        var receipt = new Ref<Receipt>();
        if (ff is { } f) foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.SetFastForward(f)), receipt)) yield return s;
        if (auto is { } a) foreach (var s in ctx.WaitReceipt(ctx.Actuate(new Primitive.SetAutoStart(a)), receipt)) yield return s;
        var b = ctx.Board();
        yield return new Step.Done(new JsonObject { ["speed"] = b.Speed, ["autoStart"] = b.AutoStart });
    }

    // ---------------- capture (Read) ----------------

    private static PlanSpec Capture() => new("capture", PlanKind.Read, null,
        new[] { "prim.Capture" }, 5,
        Ex(("samplePoints", 9)),
        r =>
        {
            var n = r.Int("samplePoints", min: 3, max: 64) ?? 9;
            return ctx => CaptureRun(ctx, n);
        });

    private static IEnumerable<Step> CaptureRun(PlanContext ctx, int n)
    {
        var first = ctx.Actuate(new Primitive.Capture(n));
        yield return Step.EndOfFrameStep;
        var receipt = new Ref<Receipt>();
        foreach (var s in ctx.WaitReceipt(first, receipt)) yield return s;
        var cap = receipt.Value!.Capture;
        if (receipt.Value.Status == ReceiptStatus.Rejected || cap is null)
            throw Errors.Rejected(receipt.Value.Reason ?? RejectionReasons.Other, "The game did not return a frame.");
        var fit = AffineFit.Fit(cap.Samples, cap.Height);
        var result = new JsonObject
        {
            ["mime"] = "image/jpeg", ["jpeg"] = cap.JpegBase64, ["width"] = cap.Width, ["height"] = cap.Height,
        };
        if (fit is not null)
        {
            var m = new JsonArray();
            foreach (var v in fit.WorldToPixel) m.Add(v);
            result["worldToPixel"] = m;
            result["residualPx"] = fit.ResidualPx;
            result["samplesUsed"] = fit.Used;
        }
        yield return new Step.Done(result);
    }
}
