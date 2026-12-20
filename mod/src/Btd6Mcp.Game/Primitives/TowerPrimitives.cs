using System;
using System.Collections.Generic;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts.Unity.Bridge;

namespace Btd6Mcp.Game.World;

/// <summary>
/// Primitives on one Tower: Upgrade, UpgradeParagon, Sell, SetTargeting, SetTargetPoint and
/// ActivateAbility. Each is the bridge call the game's own selection menu makes (research 07):
/// <c>UpgradeTower(..., nonUpgradeCashInvestment: 0, ...)</c>, <c>UpgradeTowerParagon</c>,
/// <c>SellTower</c>, <c>SetNextTowerTargetType</c>, <c>ApplyTargetTypeData</c>, <c>ActivateAbility</c>.
/// The Tower is looked up again by Tower Id on every call.
/// </summary>
public sealed partial class GameWorld
{
    private static IEnumerable<CapabilitySpec> TowerPrimitiveNeeds()
    {
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.Upgrade)),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.UpgradeTower), 5),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.IsUpgradeLocked), 3),
            Need.Of<TowerToSimulation>(nameof(TowerToSimulation.IsUpgradeBlocked), 3),
            Need.Of<TowerToSimulation>(nameof(TowerToSimulation.GetUpgradeCost), 4));
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.UpgradeParagon)),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.UpgradeTowerParagon), 4),
            Need.Of<TowerToSimulation>(nameof(TowerToSimulation.CanUpgradeToParagon), 0));
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.Sell)),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.SellTower), 2),
            Need.Of<TowerToSimulation>(nameof(TowerToSimulation.IsSellingBlocked)));
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.SetTargeting)),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.SetNextTowerTargetType), 3),
            Need.Of<TowerToSimulation>(nameof(TowerToSimulation.TargetType)));
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.SetTargetPoint)),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.ApplyTargetTypeData), 4));
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.ActivateAbility)),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.ActivateAbility), 2),
            Need.Of<AbilityToSimulation>(nameof(AbilityToSimulation.IsReady)),
            Need.Of<AbilityToSimulation>(nameof(AbilityToSimulation.IsActive)),
            Need.Of<AbilityToSimulation>(nameof(AbilityToSimulation.CanUseAbility), 0));
    }

    private TowerToSimulation? TowerOrNull(UnityToSimulation bridge, int towerId) => GameAccess.FindTower(bridge, towerId);

    private Receipt NoTower(int towerId) =>
        _receipts.Rejected(Frame, RejectionReasons.Other, "no Tower with id " + towerId);

    // ---------------------------------------------------------------- Upgrade

    private Receipt Upgrade(Primitive.Upgrade p)
    {
        var bridge = GameAccess.RequireBridge();
        var tts = TowerOrNull(bridge, p.TowerId);
        if (tts == null) return NoTower(p.TowerId);
        if (p.Path is < 0 or > 2) return _receipts.Rejected(Frame, RejectionReasons.Other, "path must be 0, 1 or 2");

        var input = GameAccess.InputId(bridge);
        var view = UpgradePathOf(bridge, tts, p.Path, bridge.GetCash(input));
        if (!view.Allowed)
            return _receipts.Rejected(Frame, view.Reason ?? RejectionReasons.Other,
                view.NextPrice is double price ? $"price {price}, have {Math.Floor(bridge.GetCash(input))}" : null);

        var state = new CallbackState();
        var receipt = _receipts.Open(Frame, FromCallback(state, "UpgradeTower"));
        var towerId = p.TowerId;
        var path = p.Path;
        bridge.UpgradeTower(input, tts.Id, p.Path, nonUpgradeCashInvestment: 0,
            callback: Record(state, () => UpgradeRefusalReason(towerId, path)));
        return receipt;
    }

    private static string UpgradeRefusalReason(int towerId, int path)
    {
        var bridge = GameAccess.Bridge;
        var tts = bridge == null ? null : GameAccess.FindTower(bridge, towerId);
        if (bridge == null || tts == null) return RejectionReasons.Other;
        var view = UpgradePathOf(bridge, tts, path, bridge.GetCash(GameAccess.InputId(bridge)));
        return view.Reason ?? RejectionReasons.Other;
    }

    private Receipt UpgradeParagon(Primitive.UpgradeParagon p)
    {
        var bridge = GameAccess.RequireBridge();
        var tts = TowerOrNull(bridge, p.TowerId);
        if (tts == null) return NoTower(p.TowerId);
        var input = GameAccess.InputId(bridge);
        var paragon = ParagonOf(bridge, tts, bridge.GetCash(input));
        if (paragon == null || !paragon.Available)
            return _receipts.Rejected(Frame, paragon?.Reason ?? RejectionReasons.TierBlocked);

        var state = new CallbackState { Reason = RejectionReasons.CannotAfford };
        var receipt = _receipts.Open(Frame, FromCallback(state, "UpgradeTowerParagon"));
        // No extra Cash invested beyond the price (the confirmation popup's slider left at zero).
        bridge.UpgradeTowerParagon(input, tts.Id, nonUpgradeCashInvestment: 0, callback: Record(state));
        return receipt;
    }

    // ---------------------------------------------------------------- Sell

    private Receipt Sell(Primitive.Sell p)
    {
        var bridge = GameAccess.RequireBridge();
        var tts = TowerOrNull(bridge, p.TowerId);
        if (tts == null) return NoTower(p.TowerId);
        if (tts.IsSellingBlocked) return _receipts.Rejected(Frame, RejectionReasons.Other, "selling is blocked for this Tower");

        var towerId = p.TowerId;
        var receipt = _receipts.Open(Frame, AfterDrain(() =>
        {
            var b = GameAccess.Bridge;
            return b != null && GameAccess.FindTower(b, towerId) == null;
        }));
        bridge.SellTower(GameAccess.InputId(bridge), tts.Id);
        return receipt;
    }

    // ---------------------------------------------------------------- Targeting

    /// <summary>
    /// The game's selection menu cycles Targeting with its arrow buttons; this presses "next" as
    /// many times as it takes to reach the requested option, in the order of the model's own list.
    /// </summary>
    private Receipt SetTargeting(Primitive.SetTargeting p)
    {
        var bridge = GameAccess.RequireBridge();
        var tts = TowerOrNull(bridge, p.TowerId);
        if (tts == null) return NoTower(p.TowerId);
        if (tts.IsTargetTypeSwitchingLocked) return _receipts.Rejected(Frame, RejectionReasons.Locked);

        var options = new List<string>();
        if (tts.Def.targetTypes != null)
            foreach (var t in tts.Def.targetTypes)
                if (t != null && !string.IsNullOrEmpty(t.id)) options.Add(t.id);

        var want = options.FindIndex(o => GameAccess.Fold(o) == GameAccess.Fold(p.Targeting));
        if (want < 0) return _receipts.Rejected(Frame, RejectionReasons.Other, "not a Targeting option of this Tower: " + p.Targeting);
        var now = options.FindIndex(o => o == TargetingOf(tts));
        if (now == want) return _receipts.Accepted(Frame, "already set");

        var steps = now < 0 ? 1 : (want - now + options.Count) % options.Count;
        var target = options[want];
        var towerId = p.TowerId;
        var receipt = _receipts.Open(Frame, AfterDrain(() =>
        {
            var b = GameAccess.Bridge;
            var t = b == null ? null : GameAccess.FindTower(b, towerId);
            return t != null && TargetingOf(t) == target;
        }));
        var input = GameAccess.InputId(bridge);
        for (var i = 0; i < steps; i++)
            bridge.SetNextTowerTargetType(input, tts.Id, false);
        return receipt;
    }

    private Receipt SetTargetPoint(Primitive.SetTargetPoint p)
    {
        var bridge = GameAccess.RequireBridge();
        var tts = TowerOrNull(bridge, p.TowerId);
        if (tts == null) return NoTower(p.TowerId);
        if (string.IsNullOrEmpty(SafeTargetInputClass(tts)))
            return _receipts.Rejected(Frame, RejectionReasons.Other, "this Tower's Targeting takes no target point");

        var receipt = _receipts.Open(Frame, AfterDrain());
        bridge.ApplyTargetTypeData(GameAccess.InputId(bridge), tts.Id, tts.TargetType,
            new Il2CppAssets.Scripts.Simulation.SMath.Vector2((float)p.At.X, (float)p.At.Y));
        return receipt;
    }

    // ---------------------------------------------------------------- Abilities

    /// <summary>
    /// An Ability that needs no Ability Target, pressed: <c>ActivateAbility</c>, the call the game's
    /// button makes when its targeting mode is null (proven live). Settles once it is no longer ready.
    /// </summary>
    private Receipt ActivateAbility(Primitive.ActivateAbility p)
    {
        var bridge = GameAccess.RequireBridge();
        var tts = TowerOrNull(bridge, p.TowerId);
        if (tts == null) return NoTower(p.TowerId);

        var ability = FindAbility(tts, p.Ability);
        if (ability == null) return _receipts.Rejected(Frame, RejectionReasons.Other, "no Ability " + p.Ability + " on this Tower");
        // The button's own checks: CheckAndActivateAbility returns unless IsReady and not IsActive.
        if (ability.IsActive) return _receipts.Rejected(Frame, RejectionReasons.NotReady, "the Ability is still active");
        if (!ability.IsReady || !ability.CanUseAbility()) return _receipts.Rejected(Frame, RejectionReasons.NotReady);
        var inputClass = AbilityInputClass(ability);
        if (inputClass == UnreadableInputClass)
            return _receipts.Rejected(Frame, RejectionReasons.UiChanged, "the Ability's targeting mode could not be read; nothing was pressed");
        if (!string.IsNullOrEmpty(inputClass))
            return _receipts.Rejected(Frame, RejectionReasons.Other, "this Ability needs an Ability Target; use PrimeAbility");

        var towerId = p.TowerId;
        var abilityId = AbilityIdOf(ability);
        var receipt = _receipts.Open(Frame, AfterDrain(() => !AbilityReady(towerId, abilityId), RejectionReasons.NotReady));
        bridge.ActivateAbility(GameAccess.InputId(bridge), ability.ability.Id);
        return receipt;
    }

    /// <summary>The Tower's Ability with this id (or display name), looked up again now.</summary>
    private static AbilityToSimulation? FindAbility(TowerToSimulation tts, string ability)
    {
        if (tts.Abilities == null) return null;
        foreach (var a in tts.Abilities.ToList())
            if (a != null && (AbilityIdOf(a) == ability ||
                              GameAccess.Fold(GameAccess.Localize(a.model?.displayName)) == GameAccess.Fold(ability)))
                return a;
        return null;
    }

    private static bool AbilityReady(int towerId, string abilityId)
    {
        var bridge = GameAccess.Bridge;
        var tts = bridge == null ? null : GameAccess.FindTower(bridge, towerId);
        if (tts?.Abilities == null) return false;
        foreach (var a in tts.Abilities.ToList())
            if (a != null && AbilityIdOf(a) == abilityId)
                return a.IsReady;
        return false;
    }
}
