using Microsoft.Xna.Framework;

namespace Myria.Mono.World;

/// <summary>
/// The fixed points of the world layout: the town buildings NPCs live in (drawn by
/// <see cref="SceneryPlacer"/>) and one waypoint shrine per city centre (drawn from
/// <see cref="WorldWaypoint"/>'s own mesh). The scenery itself comes from WorldDecorations and the
/// SceneryPlacer; this class used to build random box decorations per face too, which were never
/// drawn and are gone.
/// </summary>
public static class WorldDecorationSpawner
{
    public static (IReadOnlyList<WorldBuilding> buildings, IReadOnlyList<WorldWaypoint> waypoints) Build(
        NavMesh navMesh, float[] heights)
    {
        var buildings = new List<WorldBuilding>();
        var waypoints = new List<WorldWaypoint>();

        // One shrine per town (the centre of its first face), the same list the realm uses.
        foreach (var w in Myria.Mono.Lib.Navigation.Waypoints.Build(navMesh))
        {
            int fi = navMesh.FindFaceIndex(w.Position);
            float y = fi >= 0 ? TerrainHeights.GetHeight(heights, navMesh, fi, w.Position.X, w.Position.Y) : 0f;
            waypoints.Add(new WorldWaypoint(w.Name, w.RoomId, new Vector3(w.Position.X, y, w.Position.Y)));
        }
        buildings.AddRange(RoyasValley.Buildings(navMesh));   // Royas' houses along its path
        return (buildings, waypoints);
    }
}
