using System.Collections.Generic;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts.Models.Map;

namespace Btd6Mcp.Game.World;

/// <summary>
/// The <c>map</c> lens: the Match model's own Placement Areas (polygons) and Track (path
/// polylines), in World Positions. Read live from the running game (ADR 0006).
/// </summary>
public sealed partial class GameWorld
{
    private static IEnumerable<CapabilitySpec> MapNeeds()
    {
        yield return Spec(ProbeRunner.Lens(Lenses.Map),
            Need.Of<MapModel>(nameof(MapModel.areas)),
            Need.Of<MapModel>(nameof(MapModel.paths)),
            Need.Of<AreaModel>(nameof(AreaModel.polygon)),
            Need.Of<AreaModel>(nameof(AreaModel.type)),
            Need.Of<PathModel>(nameof(PathModel.points)),
            Need.Of<PointInfo>(nameof(PointInfo.point)));
    }

    private MapView? ReadMap()
    {
        var bridge = GameAccess.Bridge;
        var map = bridge?.Model?.map;
        if (map == null) return null;

        var areas = new List<PlacementAreaView>();
        if (map.areas != null)
            foreach (var area in map.areas)
            {
                if (area?.polygon?.points == null || area.isDisabled) continue;
                var polygon = new List<WorldPosition>();
                foreach (var p in area.polygon.points)
                    polygon.Add(new WorldPosition(GameAccess.Round2(p.x), GameAccess.Round2(p.y)));
                areas.Add(new PlacementAreaView(AreaKindOf(area), polygon));
            }

        var tracks = new List<TrackView>();
        if (map.paths != null)
            foreach (var path in map.paths)
            {
                if (path?.points == null || path.isHidden) continue;
                var points = new List<WorldPosition>();
                foreach (var p in path.points)
                    points.Add(new WorldPosition(GameAccess.Round2(p.point.x), GameAccess.Round2(p.point.y)));
                tracks.Add(new TrackView(points));
            }

        var id = map.mapName ?? "";
        return new MapView(id, GameAccess.Localize(id), areas, tracks);
    }

    private static string AreaKindOf(AreaModel area)
    {
        if (area.isBlocker) return AreaKinds.Blocked;
        var t = area.type;
        if (t == AreaType.track) return AreaKinds.Track;
        if (t == AreaType.water || t == AreaType.shallowWater || t == AreaType.waterMermonkey) return AreaKinds.Water;
        if (t == AreaType.unplaceable) return AreaKinds.Blocked;
        return AreaKinds.Land;
    }
}
