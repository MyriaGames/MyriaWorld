using Microsoft.Xna.Framework;

namespace Myria.Mono.World;

/// <summary>
/// Royas (Hāiyōfu, see Myria.Story "Hāiyōfu.md") and its valley, as the client dresses them. Most of
/// the village stands on the stream's west bank: Taro's forge and his house by the shrine yard, where
/// the trail from Hydea comes in from the west and turns south; the healer, the trader and the guild
/// along the trail. Across the footbridge, a few houses on the east bank with a goat pen. Each NPC
/// stands in front of its door, by the path. Positions are world.json's (tools/eastern-valley.mjs);
/// RoyasValleyTests keep them on the ground and clear of the water and the paths.
/// Also where the valley's trees, rocks and cairns go, and the village's fences and woodpiles.
/// </summary>
public static class RoyasValley
{
    public const string Town = "Royas";
    public const int RoomId = 1;
    public const float PlotRadius = 8f;   // ground kept level around a building

    /// <summary>(building, NPC id or "", NPC spot, building centre).</summary>
    private static readonly (string Building, string Npc, Vector2 NpcAt, Vector2 House)[] Plan =
    [
        // West bank, round the shrine yard: the forge and Taro's house beside it.
        ("Smithy",             "smith_default",     new(-9f, 10.5f),   new(-11f, 19.5f)),
        ("House",              "",                  new(-27f, 12f),    new(-27f, 21f)),
        // West bank, along the trail south.
        ("Adventurers' Guild", "adventurers_guild", new(-24f, -4.5f),  new(-30f, -15f)),
        ("Healer's House",     "healer_default",    new(-16.5f, -36f), new(-28f, -36f)),
        ("Trader's House",     "trader_default",    new(-18.5f, -56f), new(-30f, -56f)),
        // East bank, over the footbridge.
        ("Villager House",     "villager_ceralith", new(24f, 2f),      new(31f, 5f)),
        ("House",              "",                  new(24f, -30f),    new(31f, -30f)),
    ];

    /// <summary>The buildings (an NPC's, or a plain house), each with the NPC's spot and the building's
    /// centre. Empty without the Royas yard (a test mesh).</summary>
    public static List<WorldBuilding> Buildings(NavMesh mesh)
    {
        var list = new List<WorldBuilding>();
        if (!HasRoyas(mesh)) return list;
        foreach (var p in Plan) list.Add(new WorldBuilding(p.Building, p.Npc, p.NpcAt.X, p.NpcAt.Y, p.House));
        return list;
    }

    private static bool HasRoyas(NavMesh mesh) =>
        mesh.Valleys.Count > 0 && mesh.FaceAt(new Vector2(-10f, 2f)) is { RoomId: RoomId };

    /// <summary>Building plots, kept level by the valley terrain.</summary>
    public static List<(Vector2 Center, float Radius)> Plots(NavMesh mesh) =>
        Buildings(mesh).Where(b => b.House is not null).Select(b => (b.House!.Value, PlotRadius)).ToList();

    /// <summary>Fenced patches: kitchen gardens behind the west-bank houses, the goat pen on the east
    /// bank (centre, half size).</summary>
    public static IReadOnlyList<(Vector2 Center, Vector2 Half)> Fences(NavMesh mesh) => !HasRoyas(mesh) ? [] :
    [
        (new(-41f, 22f), new(4f, 3f)),
        (new(-43f, -36f), new(4f, 3.5f)),
        (new(-44f, -57f), new(4.5f, 3f)),
        (new(32f, -13f), new(5f, 3.5f)),
    ];

    /// <summary>Woodpiles stacked along walls (spot, along which axis: true = x).</summary>
    public static IReadOnlyList<(Vector2 Spot, bool AlongX)> Woodpiles(NavMesh mesh) => !HasRoyas(mesh) ? [] :
    [
        (new(-2.5f, 19f), false), (new(-27f, 28.5f), true), (new(-36f, -15f), false), (new(38f, 5f), false), (new(31f, -37.5f), true),
    ];

    /// <summary>Where trees, rocks, bushes and cairns go in the valley: alders and willows along the
    /// stream, birch on the meadows, pines on the mountains' lower slopes, rocks by the water, cairns
    /// along the trail south. Clear of the paths, the water, the buildings and the fences. Deterministic.</summary>
    public static List<(string Kind, Vector2 Spot, float Size)> Dressing(NavMesh mesh, TerrainDetail? detail)
    {
        var list = new List<(string, Vector2, float)>();
        if (!HasRoyas(mesh) || detail is null) return list;
        var plots = Plots(mesh);
        var fences = Fences(mesh);
        var trails = mesh.Valleys.SelectMany(v => v.Trails).ToList();
        var rng = new Random(4711);
        var taken = new List<Vector2>();
        float half = mesh.Brooks.Count > 0 ? mesh.Brooks[0].Width / 2f : 2.5f;

        bool OnPath(Vector2 p, float clear)
        {
            if (trails.Any(t => t.DistanceTo(p) < clear)) return true;
            int f = mesh.FindFaceIndex(p);
            if (f >= 0 && mesh.Faces[f].Terrain is "dirt" or "city" or "bridge") return true;
            foreach (var d in new[] { new Vector2(clear, 0), new Vector2(-clear, 0), new Vector2(0, clear), new Vector2(0, -clear) })
            {
                int g = mesh.FindFaceIndex(p + d);
                if (g >= 0 && mesh.Faces[g].Terrain is "dirt" or "city" or "bridge") return true;
            }
            return false;
        }
        bool Clear(Vector2 p, float fromPath, float fromWater, float fromOthers, bool onGround)
        {
            int face = mesh.FindFaceIndex(p);
            if (onGround ? !detail.Covers(face) : face >= 0) return false;
            if (detail.Lakes.Any(l => l.Contains(p))) return false;
            if (OnPath(p, fromPath)) return false;
            if (detail.StreamDistance(p) < fromWater) return false;
            if (plots.Any(q => Vector2.Distance(p, q.Center) < q.Radius + 3f)) return false;
            if (fences.Any(f => MathF.Abs(p.X - f.Center.X) < f.Half.X + 2f && MathF.Abs(p.Y - f.Center.Y) < f.Half.Y + 2f)) return false;
            return taken.All(q => Vector2.Distance(p, q) >= fromOthers);
        }
        void Add(string kind, Vector2 p, float size) { taken.Add(p); list.Add((kind, p, size)); }

        // Alders and willows along the stream, in loose clumps.
        for (int tries = 0; tries < 1500 && list.Count < 70; tries++)
        {
            var brook = mesh.Brooks[0];
            int seg = rng.Next(brook.Points.Count - 1);
            Vector2 a = brook.Points[seg], b = brook.Points[seg + 1];
            var dir = Vector2.Normalize(b - a);
            var side = new Vector2(-dir.Y, dir.X) * (rng.Next(2) == 0 ? 1f : -1f);
            var p = Vector2.Lerp(a, b, rng.NextSingle()) + side * (half + 4f + rng.NextSingle() * 9f);
            if (!Clear(p, 5f, half + 3.5f, 6f, onGround: true)) continue;
            Add("tree", p, 0.75f + rng.NextSingle() * 0.35f);
        }
        // Birch patches on the meadows.
        for (int tries = 0; tries < 600 && list.Count < 110; tries++)
        {
            var centre = new Vector2(-80f + rng.NextSingle() * 150f, -800f + rng.NextSingle() * 880f);
            if (!Clear(centre, 8f, 12f, 14f, onGround: true)) continue;
            int n = 3 + rng.Next(4);
            for (int k = 0; k < n; k++)
            {
                var p = centre + new Vector2(rng.NextSingle() - 0.5f, rng.NextSingle() - 0.5f) * 14f;
                if (Clear(p, 6f, 10f, 4.5f, onGround: true)) Add("tree", p, 0.8f + rng.NextSingle() * 0.3f);
            }
        }
        // Pines on the mountains' lower slopes (off the faces).
        if (detail.Mountains is { } m)
        {
            var pts = m.Points;
            for (int tries = 0; tries < 6000 && list.Count < 330; tries++)
            {
                int i = rng.Next(m.Terrain.GetLength(0)), j = rng.Next(m.Terrain.GetLength(1));
                if (m.Terrain[i, j] != "forest") continue;
                var c = new Vector2(pts[i, j].X, pts[i, j].Z) + new Vector2(rng.NextSingle(), rng.NextSingle()) * TerrainDetail.MountainCell;
                if (!Clear(c, 3f, half + 4f, 5f, onGround: false)) continue;
                Add("tree", c, 0.9f + rng.NextSingle() * 0.45f);
            }
        }
        // Rocks and bushes by the water.
        for (int tries = 0; tries < 900 && list.Count < 400; tries++)
        {
            var brook = mesh.Brooks[0];
            int seg = rng.Next(brook.Points.Count - 1);
            Vector2 a = brook.Points[seg], b = brook.Points[seg + 1];
            var dir = Vector2.Normalize(b - a);
            var side = new Vector2(-dir.Y, dir.X) * (rng.Next(2) == 0 ? 1f : -1f);
            var p = Vector2.Lerp(a, b, rng.NextSingle()) + side * (half + 0.8f + rng.NextSingle() * 2.5f);
            if (!Clear(p, 4f, half + 0.6f, 2.5f, onGround: true)) continue;
            Add(rng.Next(3) == 0 ? "bush" : "rock", p, 0.7f + rng.NextSingle() * 0.6f);
        }
        // Cairns beside the trail south, where it fades across the meadows.
        foreach (var t in trails.Where(t => t.Points.Count > 1))
            for (float along = 60f; ; along += 90f)
            {
                if (PointAlong(t.Points, along) is not { } at) break;
                var p = at.Point + new Vector2(-at.Dir.Y, at.Dir.X) * 3f;
                if (!detail.Covers(mesh.FindFaceIndex(p)) || mesh.FaceAt(p)?.RoomId == RoomId) continue;
                list.Add(("cairn", p, 1f));
            }
        return list;
    }

    private static (Vector2 Point, Vector2 Dir)? PointAlong(IReadOnlyList<System.Numerics.Vector2> pts, float distance)
    {
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            Vector2 a = pts[i], b = pts[i + 1];
            float len = Vector2.Distance(a, b);
            if (distance <= len) return (Vector2.Lerp(a, b, distance / len), (b - a) / len);
            distance -= len;
        }
        return null;
    }
}
