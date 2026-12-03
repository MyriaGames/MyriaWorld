using Microsoft.Xna.Framework;

namespace Myria.Mono.World;

/// <summary>
/// Royas, the valley village: its buildings stand along the path from the south gate over the
/// bridge and the plaza to the north gate, the smithy and the trading post (and the mill, by the
/// water) before the bridge, the healer, the Adventurers' Guild and the villager after it. Each NPC
/// stands at the path in front of its door. Positions are kept relative to the bridge (across the
/// path, along it), so they follow world.json's brook. Also where the valley's trees and rocks go.
/// </summary>
public static class RoyasValley
{
    public const string Town = "Royas";
    public const float PlotRadius = 8f;   // ground kept level around a building

    /// <summary>(building, NPC id or "", NPC spot across/along the path, building centre across/along).
    /// Across: + is east of the path. Along: + is north of the bridge (the plaza is at 17).</summary>
    private static readonly (string Building, string Npc, float NpcU, float NpcV, float U, float V)[] Plan =
    [
        // Before the bridge (south half).
        ("Smithy",              "smith_default",      -4.5f, -24f, -12.5f, -24f),
        ("Trading Post",        "trader_default",      4.5f, -31f,  12.5f, -31f),
        ("House",               "",                   -4.5f, -41f, -12.5f, -41f),
        ("House",               "",                    4.5f, -15f,  12.5f, -15f),
        ("Mill",                "",                  -24f,   -9f,  -31f,  -10.5f),
        // After the bridge (north half): around the plaza and up the path.
        ("Healer's House",      "healer_default",    -10.5f, 17f, -18.5f,  17f),
        ("Adventurers' Guild",  "adventurers_guild",  10.5f, 17f,  18.5f,  17f),
        ("Villager House",      "villager_ceralith",  -4.5f, 36f, -12.5f,  36f),
        ("House",               "",                    4.5f, 40f,  12.5f,  40f),
        ("House",               "",                    4.5f, 54f,  12.5f,  54f),
    ];

    /// <summary>The bridge Royas' layout hangs on, with the directions across and along the path.</summary>
    private static (Vector2 At, Vector2 Across, Vector2 Along)? Frame(NavMesh mesh)
    {
        var wall = mesh.Walls.Walls.FirstOrDefault(w => w.Name == Town);
        if (wall is null) return null;
        foreach (var brook in mesh.Brooks)
            foreach (var bridge in brook.Bridges)
                if (wall.Encloses(bridge.At))
                {
                    Vector2 along = bridge.Along;
                    return (bridge.At, new Vector2(along.Y, -along.X), along);
                }
        return null;
    }

    private static Vector2 At((Vector2 At, Vector2 Across, Vector2 Along) f, float u, float v) => f.At + f.Across * u + f.Along * v;

    /// <summary>The buildings (an NPC's, or a plain house), each with the NPC's spot and the building's centre.</summary>
    public static List<WorldBuilding> Buildings(NavMesh mesh)
    {
        var list = new List<WorldBuilding>();
        if (Frame(mesh) is not { } f) return list;
        foreach (var p in Plan)
        {
            var npc = At(f, p.NpcU, p.NpcV);
            list.Add(new WorldBuilding(p.Building, p.Npc, npc.X, npc.Y, At(f, p.U, p.V)));
        }
        return list;
    }

    /// <summary>Building plots, kept level by the valley terrain.</summary>
    public static List<(Vector2 Center, float Radius)> Plots(NavMesh mesh) =>
        Buildings(mesh).Where(b => b.House is not null).Select(b => (b.House!.Value, PlotRadius)).ToList();

    /// <summary>Where trees, rocks and bushes go: on the valley's grass, clear of the path, the
    /// water, the buildings and the walls. Deterministic.</summary>
    public static List<(string Kind, Vector2 Spot, float Size)> Dressing(NavMesh mesh)
    {
        var list = new List<(string, Vector2, float)>();
        var wall = mesh.Walls.Walls.FirstOrDefault(w => w.Name == Town);
        if (wall is null || Frame(mesh) is not { } f) return list;
        var brook = mesh.Brooks.FirstOrDefault(b => b.Points.Count > 1 && wall.Encloses(b.Points[b.Points.Count / 2]));
        var plots = Plots(mesh);
        var gates = wall.Gates.Select(g => (Vector2)g.Center).ToList();
        var rng = new Random(4711);
        var taken = new List<Vector2>();

        bool Clear(Vector2 p, float fromPath, float fromWater, float fromOthers)
        {
            int face = mesh.FindFaceIndex(p);
            if (face < 0 || mesh.Faces[face].Terrain != "grass" || !wall.Encloses(p)) return false;
            if (mesh.Walls.DistanceTo(p) < 4f) return false;
            if (gates.Count > 1 && NavMeshXnaExtensions.DistanceToSegment(p, gates[0], gates[1]) < fromPath) return false;
            if (brook != null && brook.DistanceTo(p) < fromWater) return false;
            if (plots.Any(q => Vector2.Distance(p, q.Center) < q.Radius + 2f)) return false;
            if (Vector2.Distance(p, At(f, 0f, 17f)) < 14f) return false;   // the plaza
            return taken.All(q => Vector2.Distance(p, q) >= fromOthers);
        }

        // Trees on the valley's sides, thinning toward the water.
        for (int tries = 0; tries < 900 && list.Count < 34; tries++)
        {
            var p = At(f, -70f + rng.NextSingle() * 140f, -60f + rng.NextSingle() * 125f);
            if (!Clear(p, 9f, 9f, 7f)) continue;
            taken.Add(p);
            list.Add(("tree", p, 0.85f + rng.NextSingle() * 0.4f));
        }
        // Rocks and bushes along the brook and by the walls.
        if (brook != null)
            for (int tries = 0; tries < 600 && list.Count < 60; tries++)
            {
                int seg = rng.Next(brook.Points.Count - 1);
                Vector2 a = brook.Points[seg], b = brook.Points[seg + 1];
                var dir = Vector2.Normalize(b - a);
                var side = new Vector2(-dir.Y, dir.X) * (rng.Next(2) == 0 ? 1f : -1f);
                var p = Vector2.Lerp(a, b, rng.NextSingle()) + side * (brook.Width / 2f + 1.2f + rng.NextSingle() * 2.5f);
                if (!Clear(p, 5f, brook.Width / 2f + 1f, 2.5f)) continue;
                taken.Add(p);
                list.Add((rng.Next(3) == 0 ? "bush" : "rock", p, 0.7f + rng.NextSingle() * 0.6f));
            }
        return list;
    }
}
