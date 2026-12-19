using System;
using System.Collections.Generic;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts;
using Il2CppAssets.Scripts.Unity.Bridge;

namespace Btd6Mcp.Game.World;

/// <summary>
/// <c>Place(type, pos)</c>: the game's own <c>CreateTowerAt</c> with every check on, no cost
/// override and cash deducted, exactly as proven live (research 07). The game's own
/// <c>CanPlaceTowerAt</c> and price are asked first, so a refusal names its reason; the game's
/// callback then settles the receipt, and the new Tower is found by diffing Tower Ids.
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>Frames to wait for CreateTowerAt's callback before giving up on it.</summary>
    private const long PlaceCallbackFrames = 300;

    /// <summary>Frames to look for the new Tower after a true callback.</summary>
    private const long NewTowerFrames = 60;

    private static IEnumerable<CapabilitySpec> PlaceNeeds()
    {
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.Place)),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.CreateTowerAt), 12),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.CanPlaceTowerAt), 4),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.GetTowerCost), 2),
            Need.Of<ObjectId>(nameof(ObjectId.Invalid)));
    }

    private sealed class CallbackState
    {
        public bool? Ok;
        public long AtFrame;
        public string Reason = RejectionReasons.Other;
    }

    private Receipt Place(Primitive.Place p)
    {
        var bridge = GameAccess.RequireBridge();
        var input = GameAccess.InputId(bridge);
        var model = bridge.Model.GetTowerFromId(p.TowerType);
        if (model == null)
            return _receipts.Rejected(Frame, RejectionReasons.Other, "no Tower Type with id " + p.TowerType);

        var player = Player();
        if (player != null)
        {
            var unlocked = model.IsHero()
                ? player.HasUnlockedHero(p.TowerType, false)
                : player.HasUnlockedTower(p.TowerType, false);
            if (!unlocked) return _receipts.Rejected(Frame, RejectionReasons.Locked);
        }

        var pos = GameAccess.ToVector(p.At);
        if (!bridge.CanPlaceTowerAt(pos, model, input, ObjectId.Invalid))
            return _receipts.Rejected(Frame, RejectionReasons.InvalidPlacement);
        var cost = bridge.GetTowerCost(model, input);
        var cash = bridge.GetCash(input);
        if (cost > cash)
            return _receipts.Rejected(Frame, RejectionReasons.CannotAfford, $"price {Math.Round(cost)}, have {Math.Floor(cash)}");

        var before = new HashSet<int>();
        foreach (var t in GameAccess.Towers(bridge)) before.Add(t.Id.Id);

        var state = new CallbackState();
        var receipt = _receipts.Open(Frame, (pending, frames) =>
        {
            if (state.Ok == null)
                return frames > PlaceCallbackFrames
                    ? pending with { Status = ReceiptStatus.Rejected, Reason = RejectionReasons.Other, Raw = "no callback from CreateTowerAt" }
                    : null;
            if (state.Ok == false)
                return pending with { Status = ReceiptStatus.Rejected, Reason = state.Reason, Raw = "CreateTowerAt callback false" };
            if (NewTowerId(before, p.TowerType) is int towerId)
                return pending with { Status = ReceiptStatus.Accepted, TowerId = towerId };
            return Frame - state.AtFrame > NewTowerFrames
                ? pending with { Status = ReceiptStatus.Accepted, Raw = "placed, but the new Tower was not found" }
                : null;
        });

        var type = p.TowerType;
        var callback = Record(state, () => PlacementRefusalReason(type));
        bridge.CreateTowerAt(input, pos, model, ObjectId.Invalid,
            isInstaTower: false,
            callback: callback,
            ignoreInventoryChecks: false,
            ignorePlacementChecks: false,
            isEditorTower: false,
            costOverride: -1,
            deductCash: true,
            frontierId: -1);
        return receipt;
    }

    /// <summary>Why a placement the pre-checks allowed was refused: Cash moved, or something else.</summary>
    private static string PlacementRefusalReason(string type)
    {
        var bridge = GameAccess.Bridge;
        if (bridge == null) return RejectionReasons.Other;
        var input = GameAccess.InputId(bridge);
        var model = bridge.Model.GetTowerFromId(type);
        if (model != null && bridge.GetTowerCost(model, input) > bridge.GetCash(input))
            return RejectionReasons.CannotAfford;
        return RejectionReasons.Other;
    }

    /// <summary>The Tower Id that was not there before, preferring one of the placed type.</summary>
    private static int? NewTowerId(HashSet<int> before, string type)
    {
        var bridge = GameAccess.Bridge;
        if (bridge == null) return null;
        int? any = null;
        foreach (var t in GameAccess.Towers(bridge))
        {
            if (before.Contains(t.Id.Id) || t.Def == null || t.Def.isSubTower) continue;
            if (t.Def.baseId == type || t.Def.name == type) return t.Id.Id;
            any ??= t.Id.Id;
        }
        return any;
    }
}
