using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;

namespace Myria.Mono.World;

/// <summary>
/// Detailed ground for a walled town a brook runs through (Royas, a mountain-valley village): the
/// town's faces get their height from a function instead of their corners: low along the brook,
/// rising toward the valley's sides, uneven but smoothed along the path and flat where buildings
/// stand. Outside the walls that border no other ground, mountain slopes close the valley.
/// <para>
/// Visual only, like all terrain heights (the navmesh is flat). <see cref="TerrainHeights"/>
/// applies it: <see cref="TerrainHeights.GetHeight"/> asks it for its faces, and the floor
/// renderer cuts those faces into small triangles (<see cref="Subdivisions"/>) so what is drawn
/// matches. Where a town face borders a face outside (the gates), the height runs into that edge's
/// own straight line, so the floor has no cracks.
/// </para>
/// </summary>
public sealed class TerrainDetail
{
    /// <summary>Each fan triangle of a covered face is cut into Subdivisions² pieces (the same for
    /// every triangle, so shared edges line up).</summary>
    public const int Subdivisions = 40;

    public const float ValleyRise = 5f;        // brook level to the valley's sides inside the walls
    public const float ValleyWidth = 55f;      // how far from the brook the rise ends
    public const float Bumps = 1.3f;           // unevenness of the ground
    public const float EdgeBlend = 14f;        // distance over which the ground meets a gate edge
    public const float SlopeReach = 80f;       // mountain slopes outside the walls
    public const float SlopeHeight = 34f;

    private static readonly ConditionalWeakTable<float[], TerrainDetail> ByHeights = new();

    private readonly NavMesh _mesh;
    private readonly bool[] _covers;
    private readonly List<Region> _regions = new();

    private sealed class Region
    {
        public required Wall Wall;
        public required Brook Brook;
        public required List<(Vector2 A, Vector2 B)> Path;
        public required List<(Vector2 Center, float Radius)> Flats;
        public required List<(Vector2 A, Vector2 B, float HA, float HB)> Pinned;
    }

    /// <summary>One mountain slope outside a wall edge: a grid of heights (along the edge × outward).</summary>
    public sealed record Slope(Vector3[,] Points);

    public IReadOnlyList<Slope> Slopes { get; private set; } = [];

    private TerrainDetail(NavMesh mesh) { _mesh = mesh; _covers = new bool[mesh.Faces.Length]; }

    /// <summary>The detail registered for this heights array (by <see cref="Apply"/>), if any.</summary>
    public static TerrainDetail? For(float[] heights) => ByHeights.TryGetValue(heights, out var d) ? d : null;

    public bool Covers(int faceIndex) => faceIndex >= 0 && faceIndex < _covers.Length && _covers[faceIndex];

    /// <summary>Finds the brook towns of <paramref name="mesh"/>, sets their corner heights in
    /// <paramref name="heights"/> and registers the detail for it. Null: there are none.</summary>
    /// <param name="flats">Spots kept level (building plots), with their radius.</param>
    public static TerrainDetail? Apply(NavMesh mesh, float[] heights, IReadOnlyList<(Vector2 Center, float Radius)> flats)
    {
        var detail = new TerrainDetail(mesh);
        foreach (var brook in mesh.Brooks)
        {
            if (brook.Points.Count < 2) continue;
            var middle = (Vector2)brook.Points[brook.Points.Count / 2];
            var wall = mesh.Walls.Walls.FirstOrDefault(w => w.Encloses(middle));
            if (wall is null) continue;
            var region = new Region
            {
                Wall = wall, Brook = brook,
                Path = PathThroughGates(wall),
                Flats = flats.Where(f => wall.Encloses(f.Center)).ToList(),
                Pinned = new(),
            };
            for (int f = 0; f < mesh.Faces.Length; f++)
                if (wall.Encloses(Centre(mesh, f))) detail._covers[f] = true;
            detail._regions.Add(region);
        }
        if (detail._regions.Count == 0) return null;

        // A face outside with corners in the middle of a straight edge (where a town's gate edge was
        // cut at the path) draws that edge from its end corners only: those middle corners take the
        // straight line's height, so both sides agree.
        for (int f = 0; f < mesh.Faces.Length; f++)
            if (!detail._covers[f]) StraightenEdgeCorners(mesh, mesh.Faces[f].VertexIndices, heights);

        // Edges between a covered face and one outside keep their straight line (no cracks), and
        // their corners keep the heights they have; every other corner of a covered face follows
        // the function.
        var outsideVertex = new HashSet<int>();
        for (int f = 0; f < mesh.Faces.Length; f++)
            if (!detail._covers[f]) foreach (int v in mesh.Faces[f].VertexIndices) outsideVertex.Add(v);
        for (int f = 0; f < mesh.Faces.Length; f++)
        {
            if (!detail._covers[f]) continue;
            var idx = mesh.Faces[f].VertexIndices;
            for (int i = 0; i < idx.Length; i++)
            {
                int a = idx[i], b = idx[(i + 1) % idx.Length];
                if (!outsideVertex.Contains(a) || !outsideVertex.Contains(b)) continue;
                if (!mesh.Faces[f].Portals.Any(p => !detail._covers[p.Face] && ((p.VA == a && p.VB == b) || (p.VA == b && p.VB == a)))) continue;
                var region = detail.RegionOf(Centre(mesh, f));
                region?.Pinned.Add((mesh.Vertices[a], mesh.Vertices[b], heights[a], heights[b]));
            }
        }
        for (int f = 0; f < mesh.Faces.Length; f++)
        {
            if (!detail._covers[f]) continue;
            foreach (int v in mesh.Faces[f].VertexIndices)
                if (!outsideVertex.Contains(v)) heights[v] = detail.Height(mesh.Vertices[v]);
        }

        detail.Slopes = detail._regions.SelectMany(r => detail.BuildSlopes(r, heights)).ToList();
        ByHeights.AddOrUpdate(heights, detail);
        return detail;
    }

    /// <summary>Ground height at (x, z) in a covered face.</summary>
    public float Height(float x, float z) => Height(new Vector2(x, z));

    public float Height(Vector2 p)
    {
        var r = RegionOf(p) ?? _regions[0];
        float h = Shape(r, p, flatten: true);
        // Into the straight line of the nearest gate edge.
        float best = float.PositiveInfinity, edgeH = 0f;
        foreach (var (a, b, ha, hb) in r.Pinned)
        {
            var ab = b - a;
            float t = ab.LengthSquared() > 0f ? Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f) : 0f;
            float d = Vector2.Distance(p, a + ab * t);
            if (d < best) { best = d; edgeH = MathHelper.Lerp(ha, hb, t); }
        }
        if (best < EdgeBlend) h = MathHelper.Lerp(edgeH, h, Smooth(0f, EdgeBlend, best));
        return h;
    }

    private Region? RegionOf(Vector2 p) => _regions.FirstOrDefault(r => r.Wall.Encloses(p));

    private static float Shape(Region r, Vector2 p, bool flatten)
    {
        float half = r.Brook.Width / 2f;
        float d = r.Brook.DistanceTo(p);
        float h = ValleyRise * Smooth(half, ValleyWidth, d);
        // Uneven ground, calm right at the water and along the path.
        float bumps = (Noise(p.X / 19f, p.Y / 19f) - 0.5f) * 2f * Bumps
                    + (Noise(p.X / 7f + 31f, p.Y / 7f - 17f) - 0.5f) * 0.5f;
        bumps *= Smooth(half + 1f, half + 10f, d);
        float toPath = r.Path.Count == 0 ? float.PositiveInfinity
            : r.Path.Min(s => NavMeshXnaExtensions.DistanceToSegment(p, s.A, s.B));
        bumps *= 0.25f + 0.75f * Smooth(2.5f, 8f, toPath);
        h += bumps;
        if (flatten)
        {
            // Toward the level of the plot that holds this spot most (one plot, so two plots near
            // each other don't tilt one another).
            float best = 0f;
            Vector2 plot = default;
            foreach (var (c, radius) in r.Flats)
            {
                float w = 1f - Smooth(radius * 0.75f, radius * 1.5f, Vector2.Distance(p, c));
                if (w > best) { best = w; plot = c; }
            }
            if (best > 0f) h = MathHelper.Lerp(h, Shape(r, plot, flatten: false), best);
        }
        return h;
    }

    /// <summary>The town's path: gate to gate, through the bridge when there is one.</summary>
    private static List<(Vector2, Vector2)> PathThroughGates(Wall wall)
    {
        var gates = wall.Gates.Select(g => (Vector2)g.Center).ToList();
        var path = new List<(Vector2, Vector2)>();
        for (int i = 0; i + 1 < gates.Count; i++) path.Add((gates[i], gates[i + 1]));
        return path;
    }

    // ── Mountain slopes ───────────────────────────────────────────────────────

    /// <summary>For every wall edge with no ground behind it, a slope rising outward, and round its
    /// corners fans that come down to the neighbouring ground's outer edges, so the valley closes.</summary>
    private IEnumerable<Slope> BuildSlopes(Region r, float[] heights)
    {
        var ring = r.Wall.Ring;
        var middle = ring.Aggregate(Vector2.Zero, (s, p) => s + (Vector2)p) / ring.Count;
        for (int i = 0; i < ring.Count; i++)
        {
            Vector2 a = ring[i], b = ring[(i + 1) % ring.Count];
            var along = Vector2.Normalize(b - a);
            var outward = new Vector2(along.Y, -along.X);
            if (r.Wall.Encloses((a + b) / 2f + outward)) outward = -outward;
            if (_mesh.FindFaceIndex((a + b) / 2f + outward * 3f) >= 0) continue;   // ground there already

            // Behind the wall: straight out, rising.
            const int nu = 28, nv = 14;
            var strip = new Vector3[nu + 1, nv + 1];
            for (int u = 0; u <= nu; u++)
            {
                var basePt = Vector2.Lerp(a, b, u / (float)nu);
                float h0 = Height(basePt - outward * 0.5f);
                for (int v = 0; v <= nv; v++)
                {
                    var p = basePt + outward * (v / (float)nv * SlopeReach);
                    strip[u, v] = new Vector3(p.X, h0 + Rise(p, v / (float)nv), p.Y);
                }
            }
            yield return new Slope(strip);

            // Round each corner: a fan from the wall's outward line, swinging away from the town, to
            // the outer edge of the ground next to it, where the slope comes down to that edge.
            foreach (var corner in new[] { a, b })
                if (Fan(corner, outward, middle, heights) is { } fan) yield return fan;
        }
    }

    private Slope? Fan(Vector2 corner, Vector2 outward, Vector2 town, float[] heights)
    {
        if (OuterEdgeFrom(corner, heights) is not { } edge) return null;
        float from = MathF.Atan2(outward.Y, outward.X);
        var edgeDir = Vector2.Normalize(edge.B - edge.A);
        float sweep = MathF.Atan2(edgeDir.Y, edgeDir.X) - from;
        while (sweep <= -MathF.PI) sweep += MathF.Tau;
        while (sweep > MathF.PI) sweep -= MathF.Tau;
        // The short way round might pass over the town; then go the long way.
        float mid = from + sweep / 2f;
        if (Vector2.Dot(new Vector2(MathF.Cos(mid), MathF.Sin(mid)), town - corner) > 0f)
            sweep += sweep > 0f ? -MathF.Tau : MathF.Tau;
        float h0 = Height(corner + (town - corner) * 0.01f);
        int na = Math.Max(2, (int)MathF.Ceiling(MathF.Abs(sweep) / 0.12f)), nv = 14;
        var pts = new Vector3[na + 1, nv + 1];
        for (int k = 0; k <= na; k++)
        {
            float t = k / (float)na;
            float ang = from + sweep * t;
            var dir = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
            float mountain = 1f - Smooth(0.55f, 1f, t);     // down to the edge at the end
            for (int v = 0; v <= nv; v++)
            {
                float s = v / (float)nv;
                var p = corner + dir * (s * SlopeReach);
                float edgeH = EdgeHeight(edge, corner + edgeDir * (s * SlopeReach), h0);
                float flat = MathHelper.Lerp(edgeH, h0, mountain);
                pts[k, v] = new Vector3(p.X, flat + Rise(p, s) * mountain, p.Y);
            }
        }
        return new Slope(pts);
    }

    private static float Rise(Vector2 p, float s) =>
        SlopeHeight * MathF.Pow(s, 1.25f) + (Noise(p.X / 23f, p.Y / 23f) - 0.5f) * 9f * s;

    /// <summary>At a ring corner: the outer edge (away from the town, not along the wall) of the
    /// ground outside that starts there, if any.</summary>
    private (Vector2 A, Vector2 B, float HA, float HB)? OuterEdgeFrom(Vector2 corner, float[] heights)
    {
        for (int f = 0; f < _mesh.Faces.Length; f++)
        {
            if (_covers[f]) continue;
            var idx = _mesh.Faces[f].VertexIndices;
            for (int i = 0; i < idx.Length; i++)
            {
                if (Vector2.DistanceSquared(_mesh.Vertices[idx[i]], corner) > 0.01f) continue;
                foreach (int j in new[] { idx[(i + 1) % idx.Length], idx[(i + idx.Length - 1) % idx.Length] })
                {
                    Vector2 other = _mesh.Vertices[j];
                    var d = other - corner;
                    if (d.LengthSquared() < 1f) continue;
                    if (_regions.Any(r => r.Wall.Encloses(corner + d * 0.5f))) continue;
                    if (IsRingEdge(corner, other)) continue;
                    return (corner, other, heights[idx[i]], heights[j]);
                }
            }
        }
        return null;
    }

    private bool IsRingEdge(Vector2 a, Vector2 b)
    {
        foreach (var r in _regions)
            for (int i = 0; i < r.Wall.Ring.Count; i++)
            {
                Vector2 p = r.Wall.Ring[i], q = r.Wall.Ring[(i + 1) % r.Wall.Ring.Count];
                if (NavMeshXnaExtensions.DistanceToSegment(a, p, q) < 0.05f && NavMeshXnaExtensions.DistanceToSegment(b, p, q) < 0.05f) return true;
            }
        return false;
    }

    /// <summary>Height of a neighbour's edge at <paramref name="p"/> (on it), or <paramref name="none"/>.</summary>
    private static float EdgeHeight((Vector2 A, Vector2 B, float HA, float HB)? edge, Vector2 p, float none)
    {
        if (edge is not { } e) return none;
        var ab = e.B - e.A;
        float t = ab.LengthSquared() > 0f ? Vector2.Dot(p - e.A, ab) / ab.LengthSquared() : 0f;
        return MathHelper.Lerp(e.HA, e.HB, Math.Clamp(t, 0f, 1f));
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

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
