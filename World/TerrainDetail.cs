using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;

namespace Myria.Mono.World;

/// <summary>
/// The ground of a valley (world.json "valleys": Borogirotsu, Royas' valley) as one landscape: its
/// faces get their height from a function instead of their corners. The floor is low along the
/// stream (with the stream's bed cut into it, so it can be waded where there is ground over it),
/// rises toward the valley's sides, falls gently toward the south, is uneven but smoothed along the
/// paths and level where buildings stand. Round the valley, wherever its faces border no other
/// ground, mountains rise: higher on the west than on the east, with a ravine where the stream comes
/// down, a lake bed under the lakes, and fading down to any other ground next to them.
/// <para>
/// Visual only, like all terrain heights (the navmesh is flat). <see cref="TerrainHeights"/> applies
/// it: <see cref="TerrainHeights.GetHeight"/> asks it for its faces, and the floor renderer cuts those
/// faces into small triangles (<see cref="Steps"/>) so what is drawn matches. Where a valley face
/// borders a face outside the valley, the height runs into that edge's own straight line, so the
/// floor has no cracks.
/// </para>
/// </summary>
public sealed class TerrainDetail
{
    public const float CellSize = 1.6f;        // floor triangles are cut to about this size
    public const float ValleyRise = 5f;        // stream level to the valley's sides
    public const float ValleyWidth = 55f;      // how far from the stream the rise ends
    public const float Fall = 0.009f;          // the floor falls this much per unit toward the south
    public const float FootRise = 12f;         // far from the stream (the trail down the mountains) the floor climbs
    public const float FootWidth = 170f;
    public const float Bumps = 1.3f;           // unevenness of the ground
    public const float BedDepth = 1.1f;        // the stream's bed below its banks
    public const float EdgeBlend = 14f;        // distance over which the ground meets another face's edge
    public const float Reach = 90f;            // how far the mountains reach out from the valley
    public const float LakeDepth = 4f;
    public const float MountainCell = 2.5f;

    private static readonly ConditionalWeakTable<float[], TerrainDetail> ByHeights = new();

    private readonly NavMesh _mesh;
    private readonly bool[] _covers;
    private readonly List<(Vector2 Center, float Radius)> _flats;
    private readonly List<Vector2[]> _pathFaces = new();   // the village's path faces
    private readonly List<(Vector2 A, Vector2 B)> _trails = new();
    private readonly List<(Vector2 A, Vector2 B, float HA, float HB)> _pinned = new();
    private readonly List<(Vector2 A, Vector2 B, float HA, float HB)> _foreign = new();
    private readonly List<(Vector2 A, Vector2 B, Vector2 Out, bool Lake)> _boundary = new();
    private readonly List<(Vector2 A, Vector2 B)> _stream = new();
    private float _half = 2.5f;

    public IReadOnlyList<Lake> Lakes { get; }

    /// <summary>Half the stream's width.</summary>
    public float StreamHalf => _half;

    /// <summary>The mountains round the valley (and the lake beds): a grid of points, with a ground
    /// kind per cell (null: not drawn).</summary>
    public sealed record MountainGrid(Vector3[,] Points, string?[,] Terrain);

    public MountainGrid? Mountains { get; private set; }

    private TerrainDetail(NavMesh mesh, IReadOnlyList<(Vector2, float)> flats)
    {
        _mesh = mesh;
        _covers = new bool[mesh.Faces.Length];
        _flats = flats.ToList();
        Lakes = mesh.Lakes;
    }

    /// <summary>The detail registered for this heights array (by <see cref="Apply"/>), if any.</summary>
    public static TerrainDetail? For(float[] heights) => ByHeights.TryGetValue(heights, out var d) ? d : null;

    public bool Covers(int faceIndex) => faceIndex >= 0 && faceIndex < _covers.Length && _covers[faceIndex];

    /// <summary>How many pieces an edge of this length is cut into.</summary>
    public static int Steps(float length, float cell = CellSize) => Math.Clamp((int)MathF.Ceiling(length / cell), 2, 120);

    /// <summary>How small a face's floor is cut: fine in the village, coarser on the meadows beyond.</summary>
    public static float CellFor(NavFace face) => face.RoomId == RoyasValley.RoomId ? CellSize : OpenCell;

    public const float OpenCell = 4f;          // floor cells outside the village

    /// <summary>Finds the valleys of <paramref name="mesh"/>, sets their corner heights in
    /// <paramref name="heights"/> and registers the detail for it. Null: there are none.</summary>
    /// <param name="flats">Spots kept level (building plots), with their radius.</param>
    public static TerrainDetail? Apply(NavMesh mesh, float[] heights, IReadOnlyList<(Vector2 Center, float Radius)> flats)
    {
        if (mesh.Valleys.Count == 0) return null;
        var d = new TerrainDetail(mesh, flats);
        for (int f = 0; f < mesh.Faces.Length; f++)
            if (!GuildPlotsInterior(mesh.Faces[f]) && mesh.Valleys.Any(v => v.Contains(mesh.Faces[f]))) d._covers[f] = true;
        if (!d._covers.Any(c => c)) return null;

        foreach (var brook in mesh.Brooks)
        {
            d._half = brook.Width / 2f;
            for (int i = 0; i + 1 < brook.Points.Count; i++) d._stream.Add((brook.Points[i], brook.Points[i + 1]));
        }
        foreach (var t in mesh.Valleys.SelectMany(v => v.Trails))
            for (int i = 0; i + 1 < t.Points.Count; i++) d._trails.Add((t.Points[i], t.Points[i + 1]));
        for (int f = 0; f < mesh.Faces.Length; f++)
            if (d._covers[f] && mesh.Faces[f].Terrain is "dirt" or "city" or "bridge")
                d._pathFaces.Add(mesh.Faces[f].VertexIndices.Select(v => (Vector2)mesh.Vertices[v]).ToArray());

        // A face outside with corners in the middle of a straight edge (where a valley edge was cut
        // at a path) draws that edge from its end corners only: those middle corners take the
        // straight line's height, so both sides agree.
        for (int f = 0; f < mesh.Faces.Length; f++)
            if (!d._covers[f]) StraightenEdgeCorners(mesh, mesh.Faces[f].VertexIndices, heights);

        var outsideVertex = new HashSet<int>();
        for (int f = 0; f < mesh.Faces.Length; f++)
            if (!d._covers[f]) foreach (int v in mesh.Faces[f].VertexIndices) outsideVertex.Add(v);

        d.FindEdges(heights);

        // Corners of valley faces follow the function, except those shared with faces outside.
        for (int f = 0; f < mesh.Faces.Length; f++)
        {
            if (!d._covers[f]) continue;
            foreach (int v in mesh.Faces[f].VertexIndices)
                if (!outsideVertex.Contains(v)) heights[v] = d.Floor(mesh.Vertices[v]);
        }

        d.Mountains = d.BuildMountains(heights);
        ByHeights.AddOrUpdate(heights, d);
        return d;
    }

    private static bool GuildPlotsInterior(NavFace face) => Myria.Mono.Lib.Navigation.GuildPlots.IsInterior(face);

    /// <summary>Edges between valley faces and other ground (pinned), valley edges with nothing behind
    /// them (mountains rise there; not the stream's gap or a lake shore), lake shores with nothing
    /// behind them, and the edges of other ground near the valley (mountains fade down to them).</summary>
    private void FindEdges(float[] heights)
    {
        var covered = new List<Vector2>();
        for (int f = 0; f < _mesh.Faces.Length; f++)
        {
            var face = _mesh.Faces[f];
            var idx = face.VertexIndices;
            if (!_covers[f]) continue;
            var c = Centre(_mesh, f);
            for (int i = 0; i < idx.Length; i++)
            {
                int a = idx[i], b = idx[(i + 1) % idx.Length];
                Vector2 pa = _mesh.Vertices[a], pb = _mesh.Vertices[b];
                covered.Add(pa);
                int other = -1;
                foreach (var (n, va, vb) in face.Portals)
                    if ((va == a && vb == b) || (va == b && vb == a)) { other = n; break; }
                if (other >= 0)
                {
                    if (!_covers[other]) _pinned.Add((pa, pb, heights[a], heights[b]));
                    continue;
                }
                if (Vector2.DistanceSquared(pa, pb) < 1e-4f) continue;
                var along = Vector2.Normalize(pb - pa);
                var outward = new Vector2(along.Y, -along.X);
                if (Vector2.Dot(outward, (pa + pb) / 2f - c) < 0f) outward = -outward;
                var probe = (pa + pb) / 2f + outward * 1.2f;
                if (StreamDistance(probe) < _half + 0.5f) continue;                     // the stream's gap
                if (Lakes.Any(l => l.Contains(probe))) continue;                        // a lake shore
                _boundary.Add((pa, pb, outward, false));
            }
        }
        foreach (var lake in Lakes)
        {
            var ring = lake.Ring;
            var mid = ring.Aggregate(Vector2.Zero, (s, p) => s + (Vector2)p) / ring.Count;
            for (int i = 0; i < ring.Count; i++)
            {
                Vector2 a = ring[i], b = ring[(i + 1) % ring.Count];
                if (Vector2.DistanceSquared(a, b) < 1e-4f) continue;
                var along = Vector2.Normalize(b - a);
                var outward = new Vector2(along.Y, -along.X);
                if (Vector2.Dot(outward, (a + b) / 2f - mid) < 0f) outward = -outward;
                if (Covers(_mesh.FindFaceIndex((a + b) / 2f + outward * 1.2f))) continue;   // the shore
                _boundary.Add((a, b, outward, true));
            }
        }

        // Other ground near the valley.
        float minX = covered.Min(p => p.X) - Reach - 20f, maxX = covered.Max(p => p.X) + Reach + 20f;
        float minZ = covered.Min(p => p.Y) - Reach - 20f, maxZ = covered.Max(p => p.Y) + Reach + 20f;
        foreach (var l in Lakes) foreach (Vector2 p in l.Ring) { minZ = MathF.Min(minZ, p.Y - Reach - 20f); }
        for (int f = 0; f < _mesh.Faces.Length; f++)
        {
            if (_covers[f] || GuildPlotsInterior(_mesh.Faces[f])) continue;
            var idx = _mesh.Faces[f].VertexIndices;
            if (!idx.Any(v => _mesh.Vertices[v].X > minX && _mesh.Vertices[v].X < maxX && _mesh.Vertices[v].Y > minZ && _mesh.Vertices[v].Y < maxZ)) continue;
            for (int i = 0; i < idx.Length; i++)
            {
                int a = idx[i], b = idx[(i + 1) % idx.Length];
                _foreign.Add((_mesh.Vertices[a], _mesh.Vertices[b], heights[a], heights[b]));
            }
        }
    }

    // ── Heights ─────────────────────────────────────────────────────────────

    /// <summary>Ground height at (x, z), anywhere: the valley's floor on its faces, else the lake bed
    /// or the mountains round it.</summary>
    public float Height(float x, float z) => Height(new Vector2(x, z));

    public float Height(Vector2 p)
    {
        int f = _mesh.FindFaceIndex(p);
        // In a village's stream gap (no face between the banks) the valley floor goes on under the
        // water; the mountains' rise must not lift the stream there.
        return Covers(f) || (f < 0 && InStreamGap(p)) ? Floor(p) : Ground(p);
    }

    /// <summary>The top of a bridge's deck: just above the higher of its two banks.</summary>
    public float Deck(Myria.Mono.Lib.Navigation.Bridge bridge)
    {
        Vector2 at = bridge.At, along = bridge.Along;
        return MathF.Max(Height(at - along * (_half + 1f)), Height(at + along * (_half + 1f))) + 0.06f;
    }

    /// <summary>Where one walks on a valley face: on a bridge's deck there, else the floor.</summary>
    public float Walk(NavFace face, Vector2 p)
    {
        if (face.Terrain == "bridge")
            foreach (var brook in _mesh.Brooks)
                foreach (var bridge in brook.Bridges)
                    if (Vector2.Distance(p, bridge.At) < brook.Width + 4f) return Deck(bridge);
        return Floor(p);
    }

    /// <summary>The valley floor at <paramref name="p"/> (on a valley face).</summary>
    public float Floor(Vector2 p)
    {
        float h = Shape(p, flatten: true);
        // Into the straight line of the nearest edge shared with other ground.
        float best = float.PositiveInfinity, edgeH = 0f;
        foreach (var (a, b, ha, hb) in _pinned)
        {
            var ab = b - a;
            float t = ab.LengthSquared() > 0f ? Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f) : 0f;
            float dist = Vector2.Distance(p, a + ab * t);
            if (dist < best) { best = dist; edgeH = MathHelper.Lerp(ha, hb, t); }
        }
        float blend = MathF.Max(EdgeBlend, 2.5f * MathF.Abs(edgeH - h));
        if (best < blend) h = MathHelper.Lerp(edgeH, h, Smooth(0f, blend, best));
        return h;
    }

    private float Shape(Vector2 p, bool flatten)
    {
        float d = StreamDistance(p);
        float h = Fall * p.Y + ValleyRise * Smooth(_half, ValleyWidth, d) + FootRise * Smooth(ValleyWidth, FootWidth, d);
        // Uneven ground, calm right at the water and along the paths.
        float bumps = (Noise(p.X / 19f, p.Y / 19f) - 0.5f) * 2f * Bumps
                    + (Noise(p.X / 7f + 31f, p.Y / 7f - 17f) - 0.5f) * 0.5f;
        bumps *= Smooth(_half + 1f, _half + 10f, d);
        bumps *= 0.25f + 0.75f * Smooth(1.5f, 7f, PathDistance(p));
        h += bumps;
        if (flatten)
        {
            // Toward the level of the plot that holds this spot most (one plot, so two plots near
            // each other don't tilt one another).
            float best = 0f;
            Vector2 plot = default;
            foreach (var (c, radius) in _flats)
            {
                float w = 1f - Smooth(radius * 0.75f, radius * 1.5f, Vector2.Distance(p, c));
                if (w > best) { best = w; plot = c; }
            }
            if (best > 0f) h = MathHelper.Lerp(h, Shape(plot, flatten: false), best);
        }
        // The stream's bed.
        if (d < _half) h -= BedDepth * (1f - (d / _half) * (d / _half));
        return h;
    }

    /// <summary>Off the valley's faces: a lake's bed, or the mountains.</summary>
    private float Ground(Vector2 p) => Ground(p, out _, out _);

    /// <param name="reach">Distance from the valley's edge (0 on a lake).</param>
    /// <param name="rise">How high the mountains stand there over the valley.</param>
    private float Ground(Vector2 p, out float reach, out float rise)
    {
        foreach (var lake in Lakes)
            if (lake.Contains(p)) { reach = 0f; rise = 0f; return lake.Level - LakeDepth * Smooth(0f, 30f, RingDistance(lake.Ring, p)); }

        rise = Rise(p, out reach);
        float h = Shape(p, flatten: false) + rise;
        foreach (var lake in Lakes)
        {
            float dl = RingDistance(lake.Ring, p);
            if (dl < 25f) h = MathHelper.Lerp(lake.Level + 0.6f + rise, h, Smooth(0f, 25f, dl));
        }
        // Down to other ground next to the mountains.
        float best = float.PositiveInfinity, edgeH = 0f;
        foreach (var (a, b, ha, hb) in _foreign)
        {
            var ab = b - a;
            float t = ab.LengthSquared() > 0f ? Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f) : 0f;
            float dist = Vector2.Distance(p, a + ab * t);
            if (dist < best) { best = dist; edgeH = MathHelper.Lerp(ha, hb, t); }
        }
        if (best < 24f) h = MathHelper.Lerp(edgeH, h, Smooth(0f, 24f, best));
        return h;
    }

    /// <summary>How high the mountains stand over the valley at <paramref name="p"/>: rising with the
    /// distance from the valley's edge, higher toward the west, notched where the stream comes down.</summary>
    private float Rise(Vector2 p, out float reach)
    {
        float s = float.PositiveInfinity, wSum = 0f, hSum = 0f;
        foreach (var (a, b, o, _) in _boundary)
        {
            float dist = DistanceToSegment(p, a, b);
            s = MathF.Min(s, dist);
            float w = 1f / MathF.Pow(dist + 8f, 3f);
            wSum += w;
            hSum += w * (38f - 12f * o.X);   // west (o.X = -1) 50, east 26
        }
        reach = s;
        if (wSum <= 0f) return 0f;
        float t = MathF.Min(s / Reach, 1.2f);
        float rise = hSum / wSum * MathF.Pow(t, 1.25f) + (Noise(p.X / 23f, p.Y / 23f) - 0.5f) * 9f * t;
        return rise * MathHelper.Lerp(0.3f, 1f, Smooth(_half + 1f, _half + 16f, StreamDistance(p)));
    }

    // ── Mountains ───────────────────────────────────────────────────────────

    private MountainGrid? BuildMountains(float[] heights)
    {
        if (_boundary.Count == 0) return null;
        var pts = _boundary.SelectMany(e => new[] { e.A, e.B }).ToList();
        float x0 = pts.Min(p => p.X) - Reach, x1 = pts.Max(p => p.X) + Reach;
        float z0 = pts.Min(p => p.Y) - Reach, z1 = pts.Max(p => p.Y) + Reach;
        int nx = (int)MathF.Ceiling((x1 - x0) / MountainCell), nz = (int)MathF.Ceiling((z1 - z0) / MountainCell);
        var grid = new Vector3[nx + 1, nz + 1];
        var onFace = new bool[nx + 1, nz + 1];
        var reachAt = new float[nx + 1, nz + 1];
        var riseAt = new float[nx + 1, nz + 1];
        for (int i = 0; i <= nx; i++)
            for (int j = 0; j <= nz; j++)
            {
                var p = new Vector2(x0 + i * MountainCell, z0 + j * MountainCell);
                int f = _mesh.FindFaceIndex(p);
                float h;
                if (f >= 0)
                {
                    // Tucked under the ground that is there.
                    h = (_covers[f] ? Floor(p) : TerrainHeights.GetFaceHeight(heights, _mesh, f, p.X, p.Y)) - 0.5f;
                    onFace[i, j] = true;
                    reachAt[i, j] = 0f;
                }
                else
                {
                    h = Ground(p, out float s, out float rise);
                    reachAt[i, j] = s;
                    riseAt[i, j] = rise;
                }
                grid[i, j] = new Vector3(p.X, h, p.Y);
            }

        var kind = new string?[nx, nz];
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                if (onFace[i, j] && onFace[i + 1, j] && onFace[i, j + 1] && onFace[i + 1, j + 1]) continue;
                if (MathF.Min(MathF.Min(reachAt[i, j], reachAt[i + 1, j]), MathF.Min(reachAt[i, j + 1], reachAt[i + 1, j + 1])) > Reach) continue;
                var c = new Vector2(x0 + (i + 0.5f) * MountainCell, z0 + (j + 0.5f) * MountainCell);
                if (InStreamGap(c)) continue;
                if (Lakes.Any(l => l.Contains(c))) { kind[i, j] = "sand"; continue; }
                float rise = (riseAt[i, j] + riseAt[i + 1, j] + riseAt[i, j + 1] + riseAt[i + 1, j + 1]) / 4f;
                bool west = c.X < WestOf(c);
                kind[i, j] = rise > 30f && west ? "snow" : rise > 13f ? "stone" : rise > 3.5f ? "forest" : "grass";
            }
        return new MountainGrid(grid, kind);
    }

    /// <summary>The stream's x at the latitude of <paramref name="p"/> (the valley's middle).</summary>
    private float WestOf(Vector2 p)
    {
        float best = float.PositiveInfinity, x = p.X;
        foreach (var (a, b) in _stream)
        {
            float dist = DistanceToSegment(p, a, b);
            if (dist < best) { best = dist; x = (a.X + b.X) / 2f; }
        }
        return x;
    }

    /// <summary>In a village's stream gap: on the water, with valley ground on both banks.</summary>
    private bool InStreamGap(Vector2 p)
    {
        float best = float.PositiveInfinity;
        Vector2 dir = Vector2.UnitY;
        foreach (var (a, b) in _stream)
        {
            float dist = DistanceToSegment(p, a, b);
            if (dist < best && Vector2.DistanceSquared(a, b) > 1e-4f) { best = dist; dir = Vector2.Normalize(b - a); }
        }
        if (best > _half + 1.5f) return false;
        var across = new Vector2(-dir.Y, dir.X) * (_half + 3f);
        return Covers(_mesh.FindFaceIndex(p + across)) || Covers(_mesh.FindFaceIndex(p - across));
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    public float StreamDistance(Vector2 p)
    {
        float best = float.PositiveInfinity;
        foreach (var (a, b) in _stream) best = MathF.Min(best, DistanceToSegment(p, a, b));
        return best;
    }

    private float PathDistance(Vector2 p)
    {
        float best = float.PositiveInfinity;
        foreach (var (a, b) in _trails) best = MathF.Min(best, DistanceToSegment(p, a, b));
        foreach (var poly in _pathFaces)
        {
            if (InPolygon(poly, p)) return 0f;
            for (int i = 0; i < poly.Length; i++) best = MathF.Min(best, DistanceToSegment(p, poly[i], poly[(i + 1) % poly.Length]));
        }
        return best;
    }

    private static float RingDistance(IReadOnlyList<System.Numerics.Vector2> ring, Vector2 p)
    {
        float best = float.PositiveInfinity;
        for (int i = 0; i < ring.Count; i++) best = MathF.Min(best, DistanceToSegment(p, ring[i], ring[(i + 1) % ring.Count]));
        return best;
    }

    private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float l2 = ab.LengthSquared();
        float t = l2 > 0f ? Math.Clamp(Vector2.Dot(p - a, ab) / l2, 0f, 1f) : 0f;
        return Vector2.Distance(p, a + ab * t);
    }

    private static bool InPolygon(Vector2[] poly, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            Vector2 a = poly[i], b = poly[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    private static void StraightenEdgeCorners(NavMesh mesh, int[] idx, float[] heights)
    {
        int n = idx.Length;
        bool Middle(int i)
        {
            Vector2 a = mesh.Vertices[idx[(i + n - 1) % n]], p = mesh.Vertices[idx[i]], b = mesh.Vertices[idx[(i + 1) % n]];
            var ab = b - a;
            float cross = ab.X * (p.Y - a.Y) - ab.Y * (p.X - a.X);
            return MathF.Abs(cross) < 1e-3f * ab.LengthSquared() && Vector2.Dot(p - a, b - p) > 0f;
        }
        for (int i = 0; i < n; i++)
        {
            if (!Middle(i)) continue;
            int s = i, e = i;
            while (Middle((s + n - 1) % n) && (s + n - 1) % n != i) s = (s + n - 1) % n;
            while (Middle((e + 1) % n) && (e + 1) % n != i) e = (e + 1) % n;
            int ia = idx[(s + n - 1) % n], ib = idx[(e + 1) % n];
            Vector2 a = mesh.Vertices[ia], b = mesh.Vertices[ib], p = mesh.Vertices[idx[i]];
            float t = Vector2.Distance(a, p) / MathF.Max(1e-4f, Vector2.Distance(a, b));
            heights[idx[i]] = MathHelper.Lerp(heights[ia], heights[ib], t);
        }
    }

    private static Vector2 Centre(NavMesh mesh, int face)
    {
        var idx = mesh.Faces[face].VertexIndices;
        var c = Vector2.Zero;
        foreach (int v in idx) c += (Vector2)mesh.Vertices[v];
        return c / idx.Length;
    }

    private static float Smooth(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static float Hash(int ix, int iz)
    {
        float n = MathF.Sin(ix * 127.1f + iz * 311.7f) * 43758.5453f;
        return n - MathF.Floor(n);
    }

    /// <summary>Smooth value noise in 0..1.</summary>
    private static float Noise(float x, float z)
    {
        int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
        float fx = x - ix, fz = z - iz;
        float ux = fx * fx * (3 - 2 * fx), uz = fz * fz * (3 - 2 * fz);
        return MathHelper.Lerp(MathHelper.Lerp(Hash(ix, iz), Hash(ix + 1, iz), ux),
                               MathHelper.Lerp(Hash(ix, iz + 1), Hash(ix + 1, iz + 1), ux), uz);
    }
}
