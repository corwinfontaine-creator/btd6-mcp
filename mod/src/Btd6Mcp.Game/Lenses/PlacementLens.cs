using System;
using System.Collections.Generic;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts.Unity.Bridge;
using CPlacementQuery = Btd6Mcp.Core.Contract.PlacementQuery;

namespace Btd6Mcp.Game.World;

/// <summary>
/// The <c>placement(type, pos)</c> lens: whether a Tower Type can stand at a World Position and
/// at what cost, from the game's own <c>CanPlaceTowerAt</c> (it agreed with <c>CreateTowerAt</c>'s
/// callback in the live spike, research 07) and <c>GetTowerCost</c>.
/// </summary>
public sealed partial class GameWorld
{
    private static IEnumerable<CapabilitySpec> PlacementNeeds()
    {
        yield return Spec(ProbeRunner.Lens(Lenses.Placement),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.CanPlaceTowerAt), 4),
            Need.Of<UnityToSimulation>(nameof(UnityToSimulation.GetTowerCost), 2),
            Need.Of<Il2CppAssets.Scripts.Models.GameModel>(nameof(Il2CppAssets.Scripts.Models.GameModel.GetTowerFromId), 1));
    }

    private PlacementView? ReadPlacement(CPlacementQuery q)
    {
        var bridge = GameAccess.Bridge;
        if (bridge == null) return null;
        var at = new WorldPosition(q.X, q.Y);
        var model = bridge.Model.GetTowerFromId(q.Type);
        if (model == null)
            return new PlacementView(q.Type, at, false, null, RejectionReasons.Other);

        var input = GameAccess.InputId(bridge);
        var cost = Math.Round(bridge.GetTowerCost(model, input));
        var can = bridge.CanPlaceTowerAt(GameAccess.ToVector(at), model, input, Il2CppAssets.Scripts.ObjectId.Invalid);
        if (!can) return new PlacementView(q.Type, at, false, cost, RejectionReasons.InvalidPlacement);
        if (cost > bridge.GetCash(input)) return new PlacementView(q.Type, at, true, cost, RejectionReasons.CannotAfford);
        return new PlacementView(q.Type, at, true, cost);
    }
}
