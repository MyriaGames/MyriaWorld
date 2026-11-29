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
    // Pre-planned building positions for Royas (face index, center X, center Z, name, npcId)
    private static readonly (int face, float cx, float cz, string name, string npcId)[] RoyasLayout =
    [
        (  0,  10f,  30f, "Healer's House",  "healer_default"    ),
        (  0, -18f,  20f, "Villager House",  "villager_ceralith"  ),
        ( 71, -25f, -52f, "Smithy",          "smith_default"      ),
        ( 71,  -5f, -52f, "Trading Post",    "trader_default"     ),
    ];

    // Waypoints: one shrine per city center (keyed by roomId)
    private static readonly (int roomId, string name)[] WaypointDefs =
    [
        ( 1, "Royas"),
        ( 9, "Hydea"),
        (27, "Gerlyas"),
        (61, "Xarra"),
    ];

    public static (IReadOnlyList<WorldBuilding> buildings, IReadOnlyList<WorldWaypoint> waypoints) Build(
        NavMesh navMesh, float[] heights)
    {
        var buildings = new List<WorldBuilding>();
        var waypoints = new List<WorldWaypoint>();

        for (int fi = 0; fi < navMesh.Faces.Length; fi++)
        {
            if (Myria.Mono.Lib.Navigation.GuildPlots.IsInterior(navMesh.Faces[fi])) continue;   // interiors get walls instead
            PlaceWaypointIfNeeded(navMesh, fi, heights, waypoints);
            foreach (var e in RoyasLayout)
                if (e.face == fi) buildings.Add(new WorldBuilding(e.name, e.npcId, e.cx, e.cz));
        }
        return (buildings, waypoints);
    }

    // Shrine geometry lives in WorldWaypoint.MeshVerts — just register the waypoint here
    private static void PlaceWaypointIfNeeded(NavMesh navMesh, int fi, float[] heights, List<WorldWaypoint> waypoints)
    {
        var face = navMesh.Faces[fi];
        if (!face.RoomId.HasValue) return;

        var def = Array.Find(WaypointDefs, d => d.roomId == face.RoomId.Value);
        if (def == default) return;

        float cx = 0f, cz = 0f;
        foreach (int vi in face.VertexIndices)
        { cx += navMesh.Vertices[vi].X; cz += navMesh.Vertices[vi].Y; }
        cx /= face.VertexIndices.Length;
        cz /= face.VertexIndices.Length;

        float cy = TerrainHeights.GetHeight(heights, navMesh, fi, cx, cz);
        waypoints.Add(new WorldWaypoint(def.name, def.roomId, new Vector3(cx, cy, cz)));
    }
}
