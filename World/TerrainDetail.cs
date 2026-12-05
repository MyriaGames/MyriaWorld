using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;

namespace Myria.Mono.World;

/// <summary>
/// The overworld's ground as one landscape (world.json corner heights and "landscape", and the
/// "valleys"). Visual only, like all terrain heights: the navmesh is flat.
/// <list type="bullet">
/// <item>A valley (Borogirotsu, Royas') is shaped by a function: low along the stream (with the
/// stream's bed cut into it, so it can be waded where there is ground over it), rising toward its
/// sides, falling gently toward the south, uneven but smoothed along the paths and level where
/// buildings stand. Where it borders other ground it runs into that edge's straight line.</item>
/// <item>Every other face follows its corners' heights (smoothly, mean value interpolation) with
/// some unevenness (less in towns, none underground, fading out toward the valley).</item>
/// <item>Between the faces, mountains: from the height of the nearest ground they rise, gently at
/// first, toward the peaks' heights (world.json "landscape" peaks), snow high up, rock where steep;
/// a ravine where the stream comes down, a lake bed under a lake. Where two faces stand apart at
/// different heights (the pass over the slopes) that makes a cliff.</item>
/// <item>Caves and dungeons lie under the mountains: their floors follow their corners, and the
/// mountains are drawn over them (the client hides the surface while the player is underground).</item>
/// </list>
/// <see cref="TerrainHeights"/> applies it: <see cref="TerrainHeights.GetHeight"/> asks it for its
/// faces, and the floor renderer cuts those faces into small triangles (<see cref="Steps"/>) so what
/// is drawn matches.
/// </summary>
public sealed class TerrainDetail
{
    public const float CellSize = 1.6f;        // the village's floor triangles are cut to about this size
    public const float OpenCell = 5f;          // floor cells elsewhere
    public const float TownCell = 8f;          // in towns (little unevenness)
    public const float CaveCell = 10f;         // underground (none)
    public const float ValleyRise = 5f;        // stream level to the valley's sides
    public const float ValleyWidth = 55f;      // how far from the stream the rise ends
    public const float Fall = 0.009f;          // the floor falls this much per unit toward the south
    public const float FootRise = 12f;         // far from the stream (the trail down the mountains) the floor climbs
    public const float FootWidth = 170f;
    public const float Bumps = 1.3f;           // unevenness of the ground
    public const float BedDepth = 1.1f;        // the stream's bed below its banks
    public const float EdgeBlend = 14f;        // distance over which the valley meets another face's edge
    public const float LakeDepth = 4f;
    public const float Slope = 110f;           // the mountains rise toward their peaks over about this distance
    public const float Coarse = 15f;           // mountain cells far from the faces
    public const float Fine = 5f;              // and near them
    public const float Near = 30f;             // "near"
    public const float Snowline = 92f;
    public const float Treeline = 78f;
    public const float StairSlope = 0.7f;      // a terrace's stairs rise this much per unit

    private static readonly ConditionalWeakTable<float[], TerrainDetail> ByHeights = new();

    private readonly NavMesh _mesh;
    private readonly float[] _heights;
    private readonly bool[] _covers;           // faces with ground from here (all but guild interiors, with a landscape)
    private readonly bool[] _valley;           // the valley's faces (shaped by the function)
    private readonly bool[] _under;            // caves and dungeons
    private float[] _amp = [];                 // unevenness per corner
    private readonly List<(Vector2 Center, float Radius)> _flats;
    private readonly List<Vector2[]> _pathFaces = new();   // the village's path faces
    private readonly List<(Vector2 A, Vector2 B)> _trails = new();
    private readonly List<(Vector2 A, Vector2 B, float HA, float HB)> _pinned = new();    // valley edges to other ground
    private readonly List<(Vector2 A, Vector2 B, float HA, float HB)> _foreign = new();   // ground without detail near it
    private readonly List<(Vector2 A, Vector2 B, float HA, float HB)> _boundary = new();  // ground with nothing beyond
    private readonly List<(Vector2 A, Vector2 B)> _stream = new();
    private readonly List<Vector3> _peaks = new();
    private float _half = 2.5f;

    public IReadOnlyList<Lake> Lakes { get; }

    /// <summary>Half the stream's width.</summary>
    public float StreamHalf => _half;

    /// <summary>The mountains between the faces (and the lake beds), ready to draw: triangles per
    /// ground kind; and spots on their forested lower slopes near the faces (for trees).</summary>
    public sealed record MountainMesh(IReadOnlyDictionary<string, (List<Vector3> Vertices, List<int> Indices)> ByTerrain,
                                      IReadOnlyList<Vector2> ForestSpots);

    public MountainMesh? Mountains { get; private set; }

    /// <summary>Stairs between two terraces (a retaining wall's open gate): they lie on the lower
    /// terrace, from <paramref name="Center"/> on the wall's line (the top, at <paramref name="High"/>)
    /// <paramref name="Depth"/> into it (the foot, at <paramref name="Low"/>), <paramref name="Width"/> wide.</summary>
    public sealed record Stair(Vector2 Center, Vector2 Along, Vector2 IntoLow, float Width, float Depth, float Low, float High);

    public IReadOnlyList<Stair> Stairs => _stairs;
    private readonly List<Stair> _stairs = new();

    private TerrainDetail(NavMesh mesh, float[] heights, IReadOnlyList<(Vector2, float)> flats)
    {
        _mesh = mesh;
        _heights = heights;
        _covers = new bool[mesh.Faces.Length];
        _valley = new bool[mesh.Faces.Length];
        _under = new bool[mesh.Faces.Length];
        _flats = flats.ToList();
        Lakes = mesh.Lakes;
    }

    /// <summary>The detail registered for this heights array (by <see cref="Apply"/>), if any.</summary>
    public static TerrainDetail? For(float[] heights) => ByHeights.TryGetValue(heights, out var d) ? d : null;

    /// <summary>The face has its ground from here.</summary>
    public bool Covers(int faceIndex) => faceIndex >= 0 && faceIndex < _covers.Length && _covers[faceIndex];

    /// <summary>The face is one of the valley's (dressed by its own layout).</summary>
    public bool IsValley(int faceIndex) => faceIndex >= 0 && faceIndex < _valley.Length && _valley[faceIndex];

    /// <summary>The face is underground (a cave or a dungeon), under the mountains.</summary>
    public bool IsUnderground(int faceIndex) => faceIndex >= 0 && faceIndex < _under.Length && _under[faceIndex];

    /// <summary>How many rows a triangle is cut into: pieces of about <paramref name="cell"/> by area, and
    /// the longest edge cut no coarser than three cells.</summary>
    public static int Steps(float area, float longest, float cell) =>
        Math.Clamp((int)MathF.Ceiling(MathF.Max(MathF.Sqrt(2f * area) / cell, longest / (3f * cell))), 2, 120);

    /// <summary>How many pieces an edge of this length is cut into.</summary>
    public static int Steps(float length, float cell = CellSize) => Math.Clamp((int)MathF.Ceiling(length / cell), 2, 120);

    /// <summary>How small a face's floor is cut: fine in the village, coarser beyond, coarser still in
    /// towns and underground, where the ground is even.</summary>
    public static float CellFor(NavFace face) =>
        face.RoomId == RoyasValley.RoomId ? CellSize
        : face.Terrain is "cave" or "dungeon" ? CaveCell
        : face.Terrain == "city" ? TownCell
        : OpenCell;

    private static bool Underground(NavFace face) => face.Terrain is "cave" or "dungeon";

    /// <summary>Finds the valleys and the landscape of <paramref name="mesh"/>, sets the corner heights
    /// in <paramref name="heights"/> and registers the detail for it. Null: there are none.</summary>
    /// <param name="flats">Spots kept level (building plots), with their radius.</param>
    public static TerrainDetail? Apply(NavMesh mesh, float[] heights, IReadOnlyList<(Vector2 Center, float Radius)> flats)
    {
        if (mesh.Valleys.Count == 0 && mesh.Landscape is null) return null;
        var d = new TerrainDetail(mesh, heights, flats);
        for (int f = 0; f < mesh.Faces.Length; f++)
        {
            var face = mesh.Faces[f];
            if (GuildPlotsInterior(face)) continue;
            d._valley[f] = mesh.Valleys.Any(v => v.Contains(face));
            d._covers[f] = d._valley[f] || mesh.Landscape is not null;
            d._under[f] = d._covers[f] && Underground(face);
        }
        if (!d._covers.Any(c => c)) return null;

        foreach (var brook in mesh.Brooks)
        {
            d._half = brook.Width / 2f;
            for (int i = 0; i + 1 < brook.Points.Count; i++) d._stream.Add((brook.Points[i], brook.Points[i + 1]));
        }
        foreach (var t in mesh.Valleys.SelectMany(v => v.Trails))
            for (int i = 0; i + 1 < t.Points.Count; i++) d._trails.Add((t.Points[i], t.Points[i + 1]));
        for (int f = 0; f < mesh.Faces.Length; f++)
            if (d._valley[f] && mesh.Faces[f].Terrain is "dirt" or "city" or "bridge")
                d._pathFaces.Add(mesh.Faces[f].VertexIndices.Select(v => (Vector2)mesh.Vertices[v]).ToArray());
        if (mesh.Landscape is { } land) foreach (var p in land.Peaks) d._peaks.Add(new Vector3(p.X, p.Y, p.Z));

        // The landscape's corner heights.
        if (mesh.Landscape is { } l2)
            for (int v = 0; v < heights.Length && v < l2.Heights.Count; v++)
                if (!float.IsNaN(l2.Heights[v])) heights[v] = l2.Heights[v];

        // A face without detail with corners in the middle of a straight edge (where a valley edge was
        // cut at a path) draws that edge from its end corners only: those middle corners take the
        // straight line's height, so both sides agree.
        for (int f = 0; f < mesh.Faces.Length; f++)
            if (!d._covers[f]) StraightenEdgeCorners(mesh, mesh.Faces[f].VertexIndices, heights);

        // Corners the valley shares with other ground: given ones stay, the others take the valley's
        // own height there (before any edge is pinned), so both sides agree.
        var otherVertex = new HashSet<int>();
        for (int f = 0; f < mesh.Faces.Length; f++)
            if (!d._valley[f]) foreach (int v in mesh.Faces[f].VertexIndices) otherVertex.Add(v);
        for (int f = 0; f < mesh.Faces.Length; f++)
            if (d._valley[f])
                foreach (int v in mesh.Faces[f].VertexIndices)
                    if (otherVertex.Contains(v) && mesh.Landscape is { } l3 && (v >= l3.Heights.Count || float.IsNaN(l3.Heights[v])))
                        heights[v] = d.Shape(mesh.Vertices[v], flatten: true);

        d.FindStairs();
        d.FindEdges(heights);

        // Corners of valley faces follow the function, except those shared with other ground.
        for (int f = 0; f < mesh.Faces.Length; f++)
        {
            if (!d._valley[f]) continue;
            foreach (int v in mesh.Faces[f].VertexIndices)
                if (!otherVertex.Contains(v)) heights[v] = d.ValleyFloor(mesh.Vertices[v]);
        }

        // Unevenness per corner: the least of the faces round it (none where a valley or a cave is).
        d._amp = Enumerable.Repeat(1f, heights.Length).ToArray();
        for (int f = 0; f < mesh.Faces.Length; f++)
        {
            var face = mesh.Faces[f];
            float a = d._valley[f] || d._under[f] || !d._covers[f] || face.Level is not null ? 0f : face.Terrain == "city" ? 0.25f : 1f;
            foreach (int v in face.VertexIndices) d._amp[v] = MathF.Min(d._amp[v], a);
        }

        d.Mountains = d.BuildMountains();
        ByHeights.AddOrUpdate(heights, d);
        return d;
    }

    private static bool GuildPlotsInterior(NavFace face) => Myria.Mono.Lib.Navigation.GuildPlots.IsInterior(face);

    /// <summary>Valley edges against other ground (pinned); surface edges with nothing beyond (or a
    /// cave beyond: the mountain starts there), not the stream's gap or a lake shore; lake shores with
    /// nothing beyond; and the edges of ground without detail near the landscape.</summary>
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
                if (_valley[f] && other >= 0 && !_valley[other]) _pinned.Add((pa, pb, heights[a], heights[b]));
                if (_under[f]) continue;
                if (other >= 0 && !_under[other]) continue;
                if (Vector2.DistanceSquared(pa, pb) < 1e-4f) continue;
                var along = Vector2.Normalize(pb - pa);
                var outward = new Vector2(along.Y, -along.X);
                if (Vector2.Dot(outward, (pa + pb) / 2f - c) < 0f) outward = -outward;
                var probe = (pa + pb) / 2f + outward * 1.2f;
                if (other < 0 && StreamDistance(probe) < _half + 0.5f) continue;              // the stream's gap
                if (other < 0 && Lakes.Any(l => l.Contains(probe))) continue;                 // a lake shore
                if (face.Level is { } lv) _boundary.Add((pa, pb, lv, lv));   // a terrace's edge stands at its level
                else _boundary.Add((pa, pb, heights[a], heights[b]));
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
                _boundary.Add((a, b, lake.Level + 0.6f, lake.Level + 0.6f));
            }
        }
        if (covered.Count == 0) return;

        // Ground without detail near the landscape (with a landscape: only guild interiors, far away).
        float minX = covered.Min(p => p.X) - 200f, maxX = covered.Max(p => p.X) + 200f;
        float minZ = covered.Min(p => p.Y) - 200f, maxZ = covered.Max(p => p.Y) + 200f;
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

    /// <summary>Ground height at (x, z), anywhere on the surface: the floor of a face, else the lake
    /// bed or the mountains (also over a cave).</summary>
    public float Height(float x, float z) => Height(new Vector2(x, z));

    public float Height(Vector2 p)
    {
        int f = _mesh.FindFaceIndex(p);
        if (Covers(f) && !_under[f]) return Floor(p, f);
        // In a village's stream gap (no face between the banks) the valley floor goes on under the
        // water; the mountains must not lift the stream there.
        if (f < 0 && InStreamGap(p)) return ValleyFloor(p);
        return Ground(p);
    }

    /// <summary>The top of a bridge's deck: just above the higher of its two banks.</summary>
    public float Deck(Myria.Mono.Lib.Navigation.Bridge bridge)
    {
        Vector2 at = bridge.At, along = bridge.Along;
        return MathF.Max(Height(at - along * (_half + 1f)), Height(at + along * (_half + 1f))) + 0.06f;
    }

    /// <summary>Where one walks on a face: on a bridge's deck there, else the floor.</summary>
    public float Walk(int f, Vector2 p)
    {
        var face = _mesh.Faces[f];
        if (face.Terrain == "bridge")
            foreach (var brook in _mesh.Brooks)
                foreach (var bridge in brook.Bridges)
                    if (Vector2.Distance(p, bridge.At) < brook.Width + 4f) return Deck(bridge);
        return Floor(p, f);
    }

    /// <summary>The floor at <paramref name="p"/> (on a face with detail).</summary>
    public float Floor(Vector2 p) => Floor(p, _mesh.FindFaceIndex(p));

    /// <summary>The floor of face <paramref name="f"/> at <paramref name="p"/> (where one walks: up a
    /// terrace's stairs too).</summary>
    public float Floor(Vector2 p, int f)
    {
        if (f >= 0 && _mesh.Faces[f].Level is { } level) return level + StairRise(p, level);
        if (f < 0 || _valley[f] || !_covers[f]) return ValleyFloor(p);
        var idx = _mesh.Faces[f].VertexIndices;
        var (h, amp) = MeanValue(idx, p);
        return amp > 0f ? h + amp * Unevenness(p) : h;
    }

    /// <summary>The floor as drawn: a terrace level (its stairs are drawn as steps on it), else as
    /// <see cref="Floor(Vector2, int)"/>.</summary>
    public float DrawFloor(Vector2 p, int f) =>
        f >= 0 && _mesh.Faces[f].Level is { } level ? level : Floor(p, f);

    /// <summary>How far above a terrace at <paramref name="level"/> its stairs lift <paramref name="p"/>.</summary>
    private float StairRise(Vector2 p, float level)
    {
        float best = 0f;
        foreach (var s in _stairs)
        {
            if (MathF.Abs(s.Low - level) > 0.01f) continue;
            var rel = p - s.Center;
            float u = Vector2.Dot(rel, s.Along), d = Vector2.Dot(rel, s.IntoLow);
            if (MathF.Abs(u) > s.Width / 2f || d < -0.05f || d > s.Depth) continue;
            best = MathF.Max(best, (s.High - s.Low) * (1f - Math.Clamp(d, 0f, s.Depth) / s.Depth));
        }
        return best;
    }

    /// <summary>The stairs: every open gate of a terrace wall, between the terraces on its two sides.</summary>
    private void FindStairs()
    {
        foreach (var wall in _mesh.Walls.Walls)
        {
            if (wall.Kind != Myria.Mono.Lib.Navigation.Wall.TerraceKind) continue;
            foreach (var g in wall.Gates)
            {
                if (g.Closed) continue;
                Vector2 c = g.Center, along = g.Along, n = new(-along.Y, along.X);
                int fa = _mesh.FindFaceIndex(c + n * 1.5f), fb = _mesh.FindFaceIndex(c - n * 1.5f);
                if (fa < 0 || fb < 0 || _mesh.Faces[fa].Level is not { } la || _mesh.Faces[fb].Level is not { } lb) continue;
                var (lo, hi, into) = la < lb ? (la, lb, n) : (lb, la, -n);
                if (hi - lo < 0.2f) continue;
                _stairs.Add(new Stair(c, along, into, g.Width, MathF.Max(2f, (hi - lo) / StairSlope), lo, hi));
            }
        }
    }

    /// <summary>The valley's floor at <paramref name="p"/>.</summary>
    private float ValleyFloor(Vector2 p)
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

    /// <summary>Height and unevenness inside a convex face from its corners (mean value coordinates:
    /// smooth inside, straight along each edge, so neighbours agree).</summary>
    private (float H, float Amp) MeanValue(int[] idx, Vector2 p)
    {
        int n = idx.Length;
        Span<float> tans = stackalloc float[n];
        for (int i = 0; i < n; i++)
        {
            Vector2 a = _mesh.Vertices[idx[i]], b = _mesh.Vertices[idx[(i + 1) % n]];
            Vector2 da = a - p, db = b - p;
            float la = da.Length(), lb = db.Length();
            if (la < 1e-4f) return (_heights[idx[i]], _amp[idx[i]]);
            float cr = da.X * db.Y - da.Y * db.X, dot = Vector2.Dot(da, db);
            var ab = b - a;
            float lab = ab.Length();
            if (MathF.Abs(cr) < 1e-4f * la * lb && dot < 0f && lab > 0f)
            {
                // On this edge: straight between its corners.
                float t = Math.Clamp(Vector2.Dot(p - a, ab) / (lab * lab), 0f, 1f);
                int ia = idx[i], ib = idx[(i + 1) % n];
                return (MathHelper.Lerp(_heights[ia], _heights[ib], t), MathHelper.Lerp(_amp[ia], _amp[ib], t));
            }
            tans[i] = cr / (la * lb + dot);
        }
        float wSum = 0f, hSum = 0f, aSum = 0f;
        for (int i = 0; i < n; i++)
        {
            float w = (tans[(i + n - 1) % n] + tans[i]) / Vector2.Distance(_mesh.Vertices[idx[i]], p);
            wSum += w; hSum += w * _heights[idx[i]]; aSum += w * _amp[idx[i]];
        }
        if (MathF.Abs(wSum) < 1e-9f) return (_heights[idx[0]], 0f);
        return (hSum / wSum, Math.Clamp(aSum / wSum, 0f, 1f));
    }

    /// <summary>The ground's unevenness (the same everywhere, so neighbouring faces agree).</summary>
    private static float Unevenness(Vector2 p) =>
        (Noise(p.X / 19f, p.Y / 19f) - 0.5f) * 2f * Bumps + (Noise(p.X / 7f + 31f, p.Y / 7f - 17f) - 0.5f) * 0.5f;

    private float Shape(Vector2 p, bool flatten)
    {
        float d = StreamDistance(p);
        float h = Fall * p.Y + ValleyRise * Smooth(_half, ValleyWidth, d) + FootRise * Smooth(ValleyWidth, FootWidth, d);
        // Uneven ground, calm right at the water and along the paths.
        float bumps = Unevenness(p);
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

    /// <summary>Off the faces: a lake's bed, or the mountains.</summary>
    private float Ground(Vector2 p) => Ground(p, out _);

    /// <param name="reach">Distance from the nearest ground (0 on a lake).</param>
    private float Ground(Vector2 p, out float reach)
    {
        foreach (var lake in Lakes)
            if (lake.Contains(p)) { reach = 0f; return lake.Level - LakeDepth * Smooth(0f, 30f, RingDistance(lake.Ring, p)); }

        // The nearest ground's height (weighted toward the nearest edges) and how far it is.
        float s = float.PositiveInfinity, wSum = 0f, hSum = 0f;
        foreach (var (a, b, ha, hb) in _boundary)
        {
            var ab = b - a;
            float l2 = ab.LengthSquared();
            float t = l2 > 0f ? Math.Clamp(Vector2.Dot(p - a, ab) / l2, 0f, 1f) : 0f;
            float dist = Vector2.Distance(p, a + ab * t);
            s = MathF.Min(s, dist);
            float w = 1f / MathF.Pow(dist + 8f, 3f);
            wSum += w; hSum += w * MathHelper.Lerp(ha, hb, t);
        }
        reach = s;
        float baseH = wSum > 0f ? hSum / wSum : 0f;
        float peak = PeakHeight(p, baseH);
        float rise = 1f - MathF.Exp(-s / Slope);
        float h = baseH + (MathF.Max(0f, peak - baseH) + (Noise(p.X / 23f, p.Y / 23f) - 0.5f) * 14f) * rise
                        * MathHelper.Lerp(0.3f, 1f, Smooth(_half + 1f, _half + 16f, StreamDistance(p)));   // the ravine
        foreach (var lake in Lakes)
        {
            float dl = RingDistance(lake.Ring, p);
            if (dl < 25f) h = MathHelper.Lerp(lake.Level + 0.6f + (h - baseH), h, Smooth(0f, 25f, dl));
        }
        // Down to ground without detail next to the mountains.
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

    /// <summary>The height the mountains rise toward at <paramref name="p"/>: the peaks' heights, the
    /// nearest weighing most. Without peaks, 40 over the ground.</summary>
    private float PeakHeight(Vector2 p, float baseH)
    {
        if (_peaks.Count == 0) return baseH + 40f;
        float wSum = 0f, hSum = 0f;
        foreach (var q in _peaks)
        {
            float dx = q.X - p.X, dz = q.Y - p.Y;
            float w = 1f / (dx * dx + dz * dz + 100f * 100f);
            wSum += w; hSum += w * q.Z;
        }
        return hSum / wSum;
    }

    // ── Mountains ───────────────────────────────────────────────────────────

    private MountainMesh? BuildMountains()
    {
        if (_boundary.Count == 0) return null;
        var pts = _boundary.SelectMany(e => new[] { e.A, e.B }).ToList();
        const float margin = 260f;
        float x0 = pts.Min(p => p.X) - margin, x1 = pts.Max(p => p.X) + margin;
        float z0 = pts.Min(p => p.Y) - margin, z1 = pts.Max(p => p.Y) + margin;
        const int r = (int)(Coarse / Fine);
        int nx = (int)MathF.Ceiling((x1 - x0) / Coarse), nz = (int)MathF.Ceiling((z1 - z0) / Coarse);

        // Points on the fine grid (the coarse one is every r-th), computed once each.
        var cache = new Dictionary<long, (float H, bool OnFace, float Reach)>();
        (float H, bool OnFace, float Reach) At(int fi, int fj)
        {
            long key = ((long)fi << 32) | (uint)fj;
            if (cache.TryGetValue(key, out var hit)) return hit;
            var p = new Vector2(x0 + fi * Fine, z0 + fj * Fine);
            int f = _mesh.FindFaceIndex(p);
            (float, bool, float) v = Covers(f) && !_under[f]
                ? (Floor(p, f) - 0.5f, true, 0f)                     // tucked under the ground that is there
                : (Ground(p, out float reach), false, reach);
            cache[key] = v;
            return v;
        }

        var byTerrain = new Dictionary<string, (List<Vector3>, List<int>)>();
        var forest = new List<Vector2>();
        var refined = new bool[nx, nz];
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                var c = new[] { At(i * r, j * r), At(i * r + r, j * r), At(i * r + r, j * r + r), At(i * r, j * r + r) };
                refined[i, j] = c.Any(q => q.OnFace || q.Reach < Near);
            }

        void Quad(Vector2 a, Vector2 b, float ha, float hb, float hc, float hd, float size, float reach)
        {
            // a = (x, z) corner, b = (x + size, z + size); heights counter-clockwise from a.
            var centre = (a + b) / 2f;
            if (StreamDistance(centre) < _half + 1f && !Lakes.Any(l => l.Contains(centre))) return;   // the stream's channel
            if (InStreamGap(centre)) return;
            float h = (ha + hb + hc + hd) / 4f;
            float steep = MathF.Max(MathF.Max(MathF.Abs(ha - hb), MathF.Abs(hb - hc)), MathF.Max(MathF.Abs(hc - hd), MathF.Abs(hd - ha))) / size;
            string kind = Lakes.Any(l => l.Contains(centre)) ? "sand"
                        : h > Snowline ? "snow"
                        : steep > 0.9f || h > Treeline ? "stone"
                        : reach < 4f ? "grass"
                        : Noise(centre.X / 45f + 7f, centre.Y / 45f) > 0.38f ? "forest" : "grass";
            if (!byTerrain.TryGetValue(kind, out var bucket)) byTerrain[kind] = bucket = (new List<Vector3>(), new List<int>());
            int s = bucket.Item1.Count;
            bucket.Item1.Add(new Vector3(a.X, ha, a.Y)); bucket.Item1.Add(new Vector3(b.X, hb, a.Y));
            bucket.Item1.Add(new Vector3(b.X, hc, b.Y)); bucket.Item1.Add(new Vector3(a.X, hd, b.Y));
            bucket.Item2.AddRange([s, s + 1, s + 2, s, s + 2, s + 3]);
            if (kind == "forest" && reach < 70f && reach > 3f) forest.Add(centre);
        }

        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                var a = At(i * r, j * r); var b = At(i * r + r, j * r); var cc = At(i * r + r, j * r + r); var d = At(i * r, j * r + r);
                var lo = new Vector2(x0 + i * Coarse, z0 + j * Coarse);
                if (!refined[i, j])
                {
                    Quad(lo, lo + new Vector2(Coarse), a.H, b.H, cc.H, d.H, Coarse, MathF.Min(MathF.Min(a.Reach, b.Reach), MathF.Min(cc.Reach, d.Reach)));
                    continue;
                }
                // Cut r x r; along an edge next to an uncut cell, keep that cell's straight line.
                bool snapS = j > 0 && !refined[i, j - 1], snapN = j + 1 < nz && !refined[i, j + 1];
                bool snapW = i > 0 && !refined[i - 1, j], snapE = i + 1 < nx && !refined[i + 1, j];
                float H(int u, int w)
                {
                    if (w == 0 && snapS) return MathHelper.Lerp(a.H, b.H, u / (float)r);
                    if (w == r && snapN) return MathHelper.Lerp(d.H, cc.H, u / (float)r);
                    if (u == 0 && snapW) return MathHelper.Lerp(a.H, d.H, w / (float)r);
                    if (u == r && snapE) return MathHelper.Lerp(b.H, cc.H, w / (float)r);
                    return At(i * r + u, j * r + w).H;
                }
                for (int u = 0; u < r; u++)
                    for (int w = 0; w < r; w++)
                    {
                        var q00 = At(i * r + u, j * r + w); var q10 = At(i * r + u + 1, j * r + w);
                        var q11 = At(i * r + u + 1, j * r + w + 1); var q01 = At(i * r + u, j * r + w + 1);
                        if (q00.OnFace && q10.OnFace && q11.OnFace && q01.OnFace) continue;
                        var sa = lo + new Vector2(u * Fine, w * Fine);
                        Quad(sa, sa + new Vector2(Fine), H(u, w), H(u + 1, w), H(u + 1, w + 1), H(u, w + 1), Fine,
                             MathF.Min(MathF.Min(q00.Reach, q10.Reach), MathF.Min(q11.Reach, q01.Reach)));
                    }
            }
        return new MountainMesh(byTerrain, forest);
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
        return IsValley(_mesh.FindFaceIndex(p + across)) || IsValley(_mesh.FindFaceIndex(p - across));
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
