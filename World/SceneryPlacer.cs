using Microsoft.Xna.Framework;
using Myria.Mono.Lib.Navigation;
using Myria.Mono.Models;

namespace Myria.Mono.World;

/// <summary>
/// Puts the scenery models of models.json into a <see cref="PropBatch"/>: replaces the hand-placed
/// box trees, rocks and the well (<see cref="Place"/>, called by WorldDecorations), draws the town
/// buildings the NPCs live in, and scatters a few houses over the other town faces. Variants, turns
/// and sizes come from a hash of the spot, so the world looks the same every time.
/// </summary>
public sealed class SceneryPlacer
{
    private readonly ModelLibrary _lib;
    private readonly SceneryConfig _cfg;
    public PropBatch Batch { get; } = new();

    public SceneryPlacer(ModelLibrary lib) { _lib = lib; _cfg = lib.Config.Scenery; }

    private static uint Hash(Vector3 p, int salt = 0)
    {
        unchecked
        {
            uint h = 2166136261u;
            h = (h ^ (uint)(int)MathF.Round(p.X * 10f)) * 16777619u;
            h = (h ^ (uint)(int)MathF.Round(p.Z * 10f)) * 16777619u;
            h = (h ^ (uint)salt) * 16777619u;
            h ^= h >> 13; h *= 0x5bd1e995u; h ^= h >> 15;
            return h;
        }
    }

    private static float Unit(uint h) => (h & 0xFFFFFF) / (float)0x1000000;

    /// <summary>Places one prop of <paramref name="kind"/> standing on <paramref name="ground"/>
    /// (size multiplied by <paramref name="size"/>). False if that kind has no usable model, so the
    /// caller builds its box version instead.</summary>
    public bool Place(string kind, Vector3 ground, float size = 1f, float? yaw = null, bool extras = true)
    {
        if (!_cfg.Kinds.TryGetValue(kind, out var k) || k.Models.Count == 0) return false;
        var h = Hash(ground, kind.GetHashCode());
        var model = _lib.Scenery(k.Models[(int)(h % (uint)k.Models.Count)]);
        if (model is null) return false;

        float vary = 0.85f + 0.3f * Unit(h >> 3);
        var sz = model.Size;
        float scale = k.Height is float ht && sz.Y > 0f ? ht / sz.Y
                    : k.Width  is float wd && Math.Max(sz.X, sz.Z) > 0f ? wd / Math.Max(sz.X, sz.Z) : 1f;
        scale *= size * vary;
        float turn = yaw ?? Unit(h >> 7) * MathF.Tau;
        var center = new Vector3((model.Min.X + model.Max.X) * 0.5f, model.Min.Y, (model.Min.Z + model.Max.Z) * 0.5f);
        Batch.Add(model, Matrix.CreateTranslation(-center) * Matrix.CreateScale(scale) * Matrix.CreateRotationY(turn)
                         * Matrix.CreateTranslation(ground), Color.White);

        if (extras)
            for (int e = 0; e < k.Extras.Count; e++)
            {
                uint eh = Hash(ground, 101 + e);
                float ang = Unit(eh) * MathF.Tau, dist = 1.4f + 1.6f * Unit(eh >> 5);
                var spot = ground + new Vector3(MathF.Cos(ang) * dist, 0f, MathF.Sin(ang) * dist);
                Place(k.Extras[e], spot, 1f, null, extras: false);
            }
        return true;
    }

    /// <summary>The buildings NPCs live in: set back from the NPC away from the face's centre and
    /// turned toward it, so the NPC stands in front of the door.</summary>
    public void PlaceBuildings(NavMesh mesh, float[] heights, IEnumerable<WorldBuilding> buildings)
    {
        foreach (var b in buildings)
        {
            if (!_cfg.Buildings.TryGetValue(b.Name, out var file) || _lib.Scenery(file) is not { } model) continue;
            if (b.House is { } house)
            {
                // Laid out by the town (Royas): at its plot, the door toward the NPC's spot.
                var toDoor = house - new Vector2(b.CenterX, b.CenterZ);
                if (toDoor.LengthSquared() < 0.01f) toDoor = Vector2.UnitY;
                toDoor.Normalize();
                AddBuilding(mesh, heights, model, house, _cfg.BuildingWidth / Math.Max(model.Size.X, model.Size.Z), toDoor);
                continue;
            }
            var npc = new System.Numerics.Vector2(b.CenterX, b.CenterZ);
            int face = mesh.FindFaceIndex(npc);
            if (face < 0) continue;
            var c = FaceCenter(mesh, face);
            var away = new Vector2(b.CenterX - c.X, b.CenterZ - c.Y);
            if (away.LengthSquared() < 0.01f) away = Vector2.UnitY;
            away.Normalize();
            float scale = _cfg.BuildingWidth / Math.Max(model.Size.X, model.Size.Z);
            float depth = Math.Max(model.Size.X, model.Size.Z) * scale;
            var spot2 = new Vector2(b.CenterX, b.CenterZ) + away * (depth * 0.5f + 2.5f);
            AddBuilding(mesh, heights, model, spot2, scale, away);
        }
    }

    /// <summary>A few houses on town faces (terrain "city"), kept clear of <paramref name="keepClear"/>
    /// (NPCs, shrines, buildings) and of each other.</summary>
    public void PlaceTownHouses(NavMesh mesh, float[] heights, IReadOnlyList<Vector2> keepClear)
    {
        if (_cfg.HousesPerTownFace <= 0 || !_cfg.Kinds.TryGetValue("house", out var k) || k.Models.Count == 0) return;
        var placed = new List<Vector2>(keepClear);
        float width = k.Width ?? 10f;
        for (int fi = 0; fi < mesh.Faces.Length; fi++)
        {
            var face = mesh.Faces[fi];
            if (face.Terrain != "city" || GuildPlots.IsInterior(face)) continue;
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (int vi in face.VertexIndices)
            {
                var v = mesh.Vertices[vi];
                minX = Math.Min(minX, v.X); maxX = Math.Max(maxX, v.X); minZ = Math.Min(minZ, v.Y); maxZ = Math.Max(maxZ, v.Y);
            }
            float pad = width * 0.6f + 2f;
            minX += pad; maxX -= pad; minZ += pad; maxZ -= pad;
            if (minX >= maxX || minZ >= maxZ) continue;
            var c = FaceCenter(mesh, fi);
            var rng = new Random(fi * 7919 + 1234);
            int count = 0;
            for (int tries = 0; tries < 60 && count < _cfg.HousesPerTownFace; tries++)
            {
                var p = new Vector2(minX + rng.NextSingle() * (maxX - minX), minZ + rng.NextSingle() * (maxZ - minZ));
                if (mesh.FindFaceIndex(new System.Numerics.Vector2(p.X, p.Y)) != fi) continue;
                if (placed.Any(q => Vector2.DistanceSquared(p, q) < (width + 4f) * (width + 4f))) continue;
                if (mesh.Walls.DistanceTo(new System.Numerics.Vector2(p.X, p.Y)) < width * 0.75f + 3f) continue;   // clear of town walls
                if (TerrainDetail.For(heights)?.Stairs.Any(s => Vector2.Distance(p, s.Center + s.IntoLow * (s.Depth / 2f))
                        < width * 0.75f + s.Depth / 2f + s.Width / 2f + 2f) == true) continue;                       // and of a terrace's stairs
                if (mesh.Brooks.Any(br => br.DistanceTo(new System.Numerics.Vector2(p.X, p.Y)) < br.Width / 2f + width * 0.75f + 2f)) continue;   // and of streams
                var model = _lib.Scenery(k.Models[rng.Next(k.Models.Count)]);
                if (model is null) continue;
                var away = p - c;
                if (away.LengthSquared() < 0.01f) away = Vector2.UnitY;
                away.Normalize();
                AddBuilding(mesh, heights, model, p, width / Math.Max(model.Size.X, model.Size.Z), away);
                placed.Add(p);
                count++;
            }
        }
    }

    /// <summary>Rubble, barrels, crates, torches… over every cave and dungeon face, clear of
    /// <paramref name="keepClear"/> (NPCs, shrines) and of each other.</summary>
    public void PlaceDungeonDressing(NavMesh mesh, float[] heights, IReadOnlyList<Vector2> keepClear)
    {
        if (_cfg.DungeonPropsPerFace <= 0) return;
        var placed = new List<Vector2>(keepClear);
        for (int fi = 0; fi < mesh.Faces.Length; fi++)
        {
            var face = mesh.Faces[fi];
            if (face.Terrain is not ("cave" or "dungeon")) continue;
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (int vi in face.VertexIndices)
            {
                var v = mesh.Vertices[vi];
                minX = Math.Min(minX, v.X); maxX = Math.Max(maxX, v.X); minZ = Math.Min(minZ, v.Y); maxZ = Math.Max(maxZ, v.Y);
            }
            const float pad = 3f;
            minX += pad; maxX -= pad; minZ += pad; maxZ -= pad;
            if (minX >= maxX || minZ >= maxZ) continue;
            var rng = new Random(fi * 6151 + 77);
            int count = 0;
            for (int tries = 0; tries < 40 && count < _cfg.DungeonPropsPerFace; tries++)
            {
                var p = new Vector2(minX + rng.NextSingle() * (maxX - minX), minZ + rng.NextSingle() * (maxZ - minZ));
                if (mesh.FindFaceIndex(new System.Numerics.Vector2(p.X, p.Y)) != fi) continue;
                if (placed.Any(q => Vector2.DistanceSquared(p, q) < 25f)) continue;
                float y = TerrainHeights.GetHeight(heights, mesh, fi, p.X, p.Y);
                if (!Place("dungeon", new Vector3(p.X, y, p.Y))) return;
                placed.Add(p);
                count++;
            }
        }
    }

    /// <summary>The town walls (world.json "walls", the same data their collision comes from):
    /// straight pieces along every solid stretch, scaled so their depth is the wall's thickness, and
    /// a tower on every corner and beside every gate. False if the models are missing (the caller
    /// draws plain walls instead).</summary>
    public bool PlaceTownWalls(NavMesh mesh, float[] heights)
    {
        if (mesh.Walls.Walls.Count == 0) return true;
        if (_cfg.TownWall is not { } tw || _lib.Scenery(tw.Wall) is not { } piece || _lib.Scenery(tw.Tower) is not { } tower)
            return false;
        foreach (var wall in mesh.Walls.Walls)
        {
            if (wall.Kind != Wall.TownKind) continue;   // terrace walls are the TerraceRenderer's
            // The piece runs along its X axis; its Z depth is the wall body.
            float scale = wall.Thickness / Math.Max(piece.Size.Z, 0.01f);
            float pieceLen = piece.Size.X * scale;
            foreach (var seg in wall.Segments)
            {
                var a = new Vector2(seg.A.X, seg.A.Y);
                var b = new Vector2(seg.B.X, seg.B.Y);
                float len = Vector2.Distance(a, b);
                if (len < 0.01f) continue;
                var along = (b - a) / len;
                float yaw = MathF.Atan2(-along.Y, along.X);   // model X onto the wall's direction
                int n = Math.Max(1, (int)MathF.Ceiling(len / pieceLen));
                for (int i = 0; i < n; i++)                      // evenly spread, overlapping a little
                    AddStatic(mesh, heights, piece, a + along * (len * (i + 0.5f) / n), scale, yaw);
            }
            float towerScale = wall.TowerSize / Math.Max(Math.Max(tower.Size.X, tower.Size.Z), 0.01f);
            foreach (var t in wall.Towers)
            {
                // Square to the stretch of wall it stands on.
                var seg = wall.Segments.MinBy(g => WallSet.DistanceToSegment(t, g.A, g.B));
                float towerYaw = MathF.Atan2(-(seg.B.Y - seg.A.Y), seg.B.X - seg.A.X);
                AddStatic(mesh, heights, tower, new Vector2(t.X, t.Y), towerScale, towerYaw);
            }
        }
        return true;
    }

    private void AddStatic(NavMesh mesh, float[] heights, StaticModel model, Vector2 spot, float scale, float yaw)
    {
        int face = mesh.FindFaceIndex(new System.Numerics.Vector2(spot.X, spot.Y));
        float y = face >= 0 ? TerrainHeights.GetHeight(heights, mesh, face, spot.X, spot.Y)
                : TerrainDetail.For(heights) is { } detail ? detail.Height(spot)    // on the mountains beside the way
                : NearestHeight(mesh, heights, spot);
        var center = new Vector3((model.Min.X + model.Max.X) * 0.5f, model.Min.Y, (model.Min.Z + model.Max.Z) * 0.5f);
        Batch.Add(model, Matrix.CreateTranslation(-center) * Matrix.CreateScale(scale) * Matrix.CreateRotationY(yaw)
                         * Matrix.CreateTranslation(new Vector3(spot.X, y, spot.Y)), Color.White);
    }

    /// <summary>Walls stand on the walkable area's edge, so half a piece can be off the mesh: use the
    /// height a little way inward (toward the nearest face's centre).</summary>
    private static float NearestHeight(NavMesh mesh, float[] heights, Vector2 spot)
    {
        for (float r = 1f; r <= 8f; r += 1f)
            for (int k = 0; k < 8; k++)
            {
                float ang = k * MathF.Tau / 8f;
                var p = new System.Numerics.Vector2(spot.X + MathF.Cos(ang) * r, spot.Y + MathF.Sin(ang) * r);
                int f = mesh.FindFaceIndex(p);
                if (f >= 0) return TerrainHeights.GetHeight(heights, mesh, f, p.X, p.Y);
            }
        return 0f;
    }

    private void AddBuilding(NavMesh mesh, float[] heights, StaticModel model, Vector2 spot, float scale, Vector2 away)
    {
        int face = mesh.FindFaceIndex(new System.Numerics.Vector2(spot.X, spot.Y));
        float y = face >= 0 ? TerrainHeights.GetHeight(heights, mesh, face, spot.X, spot.Y) : 0f;
        // Front toward the plaza: the model's -Z side faces "back toward the centre".
        float yaw = MathF.Atan2(-away.X, -away.Y) + MathHelper.ToRadians(_cfg.Facing);
        var center = new Vector3((model.Min.X + model.Max.X) * 0.5f, model.Min.Y, (model.Min.Z + model.Max.Z) * 0.5f);
        Batch.Add(model, Matrix.CreateTranslation(-center) * Matrix.CreateScale(scale) * Matrix.CreateRotationY(yaw)
                         * Matrix.CreateTranslation(new Vector3(spot.X, y, spot.Y)), Color.White);
    }

    private static Vector2 FaceCenter(NavMesh mesh, int fi)
    {
        var face = mesh.Faces[fi];
        float cx = 0f, cz = 0f;
        foreach (int vi in face.VertexIndices) { cx += mesh.Vertices[vi].X; cz += mesh.Vertices[vi].Y; }
        return new Vector2(cx / face.VertexIndices.Length, cz / face.VertexIndices.Length);
    }
}
