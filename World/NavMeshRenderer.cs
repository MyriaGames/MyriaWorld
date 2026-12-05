using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Myria.Mono.World;

/// <summary>
/// Converts a <see cref="NavMesh"/> into GPU geometry and draws it each frame.
/// Call <see cref="Build"/> once after the mesh is loaded, then <see cref="Draw"/>
/// every frame.  Dispose to release GPU buffers.
/// </summary>
public sealed class NavMeshRenderer : IDisposable
{
    // Flat terrain tones used by the 2D minimap/world-map overlays (those stay
    // vertex-colored — no benefit from real texture sampling at that zoom level).
    private static readonly Dictionary<string, Color> TerrainColors = new()
    {
        ["grass"]    = new Color(42,  68,  42),
        ["forest"]   = new Color(28,  52,  28),
        ["dirt"]     = new Color(90,  65,  40),
        ["stone"]    = new Color(75,  75,  80),
        ["sand"]     = new Color(170, 145, 85),
        ["snow"]     = new Color(200, 210, 220),
        ["wood"]     = new Color(90,  65,  45),
        ["water"]    = new Color(30,  60, 120),
        ["cave"]     = new Color(35,  30,  40),
        ["dungeon"]  = new Color(25,  18,  30),
        ["city"]     = new Color(95,  88,  80),
        ["interior"] = new Color(145, 128, 100),
        ["bridge"]   = new Color(110, 80,  50),
    };

    /// <summary>Returns the flat floor colour for the given terrain type string
    /// (used by the 2D minimap/world-map overlays).</summary>
    public static Color TerrainColor(string terrain)
        => TerrainColors.GetValueOrDefault(terrain, new Color(50, 50, 50));

    // Use CullNone for the floor so winding order in the JSON doesn't matter.
    private static readonly RasterizerState NoCull = new() { CullMode = CullMode.None };

    // One draw group per terrain type — each needs its own bound Texture2D, so they
    // can't share a single vertex/index buffer draw call the way the old flat-colored
    // floor did.
    private sealed class TerrainGroup
    {
        public required string       Terrain;
        public required Layer        Layer;
        public required VertexBuffer Vb;
        public required IndexBuffer  Ib;
        public required int          TriCount;
    }

    /// <summary>What a draw group is part of: the surface, the underground (caves, dungeons) or the
    /// mountains between the faces. Underground, only that is drawn.</summary>
    private enum Layer { Surface, Underground, Mountain }

    private readonly List<TerrainGroup> _groups = [];

    // Portal edge lines (CPU array — small enough to not need a VB)
    private VertexPositionColor[] _portalLines = [];

    public void Build(GraphicsDevice gd, NavMesh mesh, float[] heights)
    {
        DisposeGroups();

        // World-space UV so the sampler's wrap addressing tiles the terrain texture
        // at a consistent density regardless of face size.
        const float tile = 3.0f;

        var byTerrain = new Dictionary<(string, Layer), (List<VertexPositionColorTexture> v, List<int> idx)>();
        (List<VertexPositionColorTexture> v, List<int> idx) Bucket(string terrain, Layer layer = Layer.Surface)
        {
            if (!byTerrain.TryGetValue((terrain, layer), out var b))
                byTerrain[(terrain, layer)] = b = (new List<VertexPositionColorTexture>(), new List<int>());
            return b;
        }
        static VertexPositionColorTexture Vertex(float x, float h, float z)
        {
            // Full-brightness vertex color with a subtle height-based shade so the
            // texture itself carries the terrain's hue instead of being darkened by
            // the old flat per-terrain fill color.
            float shade = Shade(h);
            return new VertexPositionColorTexture(new Vector3(x, h, z), new Color(shade, shade, shade), new Vector2(x / tile, z / tile));
        }

        var detail = TerrainDetail.For(heights);
        for (int fi = 0; fi < mesh.Faces.Length; fi++)
        {
            var face = mesh.Faces[fi];
            if (detail?.Covers(fi) == true)
            {
                // Each fan triangle cut small, heights from the detail. The bridge's face has no
                // floor: the bridge itself is drawn over the water.
                if (face.Terrain != "bridge")
                    AddDetailed(Bucket(face.Terrain, detail.IsUnderground(fi) ? Layer.Underground : Layer.Surface), mesh, fi, detail);
                continue;
            }
            var bucket = Bucket(face.Terrain);

            // Fan triangulation (correct for any convex polygon)
            int baseV = bucket.v.Count;
            foreach (int vi in face.VertexIndices)
            {
                var xz = mesh.Vertices[vi];
                bucket.v.Add(Vertex(xz.X, heights[vi], xz.Y));
            }
            for (int i = 1; i < face.VertexIndices.Length - 1; i++)
            {
                bucket.idx.Add(baseV);
                bucket.idx.Add(baseV + i);
                bucket.idx.Add(baseV + i + 1);
            }
        }

        // The mountains between the faces, and the lake beds: forest low, then rock, snow high up.
        if (detail?.Mountains is { } m)
            foreach (var (terrain, (mv, mi)) in m.ByTerrain)
            {
                var bucket = Bucket(terrain, Layer.Mountain);
                int s = bucket.v.Count;
                foreach (var q in mv) bucket.v.Add(Vertex(q.X, q.Y, q.Z));
                foreach (int k in mi) bucket.idx.Add(s + k);
            }

        foreach (var ((terrain, layer), bucket) in byTerrain)
        {
            if (bucket.v.Count == 0) continue;

            var vb = new VertexBuffer(gd, typeof(VertexPositionColorTexture), bucket.v.Count, BufferUsage.WriteOnly);
            vb.SetData(bucket.v.ToArray());
            var ib = new IndexBuffer(gd, IndexElementSize.ThirtyTwoBits, bucket.idx.Count, BufferUsage.WriteOnly);
            ib.SetData(bucket.idx.ToArray());

            _groups.Add(new TerrainGroup { Terrain = terrain, Layer = layer, Vb = vb, Ib = ib, TriCount = bucket.idx.Count / 3 });
        }

        // Portal edge lines — drawn 5 cm above floor to avoid Z-fighting
        Color portalCol = new Color(200, 170, 80, 160);
        var lines = new List<VertexPositionColor>();
        var seen  = new HashSet<(int, int)>();    // avoid drawing each portal twice

        for (int fi = 0; fi < mesh.Faces.Length; fi++)
        {
            var face = mesh.Faces[fi];
            foreach (var (other, va, vb) in face.Portals)
            {
                if (detail != null && (detail.Covers(fi) || detail.Covers(other))) continue;   // none across a valley
                var key = (Math.Min(va, vb), Math.Max(va, vb));
                if (!seen.Add(key)) continue;
                var a = mesh.Vertices[va];
                var b = mesh.Vertices[vb];
                lines.Add(new VertexPositionColor(new Vector3(a.X, heights[va] + 0.05f, a.Y), portalCol));
                lines.Add(new VertexPositionColor(new Vector3(b.X, heights[vb] + 0.05f, b.Y), portalCol));
            }
        }
        _portalLines = lines.ToArray();
    }

    /// <summary>A valley face's floor: every fan triangle cut into pieces of
    /// <see cref="TerrainDetail.CellFor"/> (fine in the village, coarser beyond), and cut finer again
    /// near the stream so its bed shows; heights from the detail. Where a finer piece meets a coarser
    /// one, its edge follows the coarser one's straight line, so there is no crack. Neighbouring fan
    /// triangles and faces may cut a shared edge differently, so those edges also get a short skirt
    /// down, hiding any hairline crack.</summary>
    private static void AddDetailed((List<VertexPositionColorTexture> v, List<int> idx) bucket, NavMesh mesh, int fi, TerrainDetail detail)
    {
        var face = mesh.Faces[fi];
        var idx = face.VertexIndices;
        float cell = TerrainDetail.CellFor(face);
        float Floor(Vector2 p) => detail.DrawFloor(p, fi);
        var corners = idx.Select(i => (Vector2)mesh.Vertices[i]).ToArray();
        // Skirts: round the face and along the fan's inner edges.
        for (int e = 0; e < corners.Length; e++) AddSkirt(bucket, Floor, corners[e], corners[(e + 1) % corners.Length]);
        for (int t = 2; t < corners.Length - 1; t++) AddSkirt(bucket, Floor, corners[0], corners[t]);
        for (int t = 1; t < corners.Length - 1; t++) AddFan(bucket, detail, Floor, corners[0], corners[t], corners[t + 1], cell);
    }

    private static VertexPositionColorTexture FloorVertex(Vector2 p, float h)
    {
        const float tile = 3.0f;
        float shade = Shade(h);
        return new VertexPositionColorTexture(new Vector3(p.X, h, p.Y), new Color(shade, shade, shade), p / tile);
    }

    private static void AddSkirt((List<VertexPositionColorTexture> v, List<int> idx) bucket, Func<Vector2, float> floor, Vector2 a, Vector2 b)
    {
        int steps = TerrainDetail.Steps(Vector2.Distance(a, b));
        for (int k = 0; k < steps; k++)
        {
            Vector2 p = Vector2.Lerp(a, b, k / (float)steps), q = Vector2.Lerp(a, b, (k + 1) / (float)steps);
            float hp = floor(p), hq = floor(q);
            int s = bucket.v.Count;
            bucket.v.Add(FloorVertex(p, hp)); bucket.v.Add(FloorVertex(q, hq));
            bucket.v.Add(FloorVertex(q, hq - 0.4f)); bucket.v.Add(FloorVertex(p, hp - 0.4f));
            bucket.idx.AddRange([s, s + 1, s + 2, s, s + 2, s + 3]);
        }
    }

    /// <summary>One fan triangle (a, b, c): a grid of n x n small triangles, those near the stream
    /// cut r x r again.</summary>
    private static void AddFan((List<VertexPositionColorTexture> v, List<int> idx) bucket, TerrainDetail detail,
                               Func<Vector2, float> floor, Vector2 a, Vector2 b, Vector2 c, float cell)
    {
        float area = MathF.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X)) / 2f;
        int n = TerrainDetail.Steps(area, MathF.Max(Vector2.Distance(a, b), MathF.Max(Vector2.Distance(b, c), Vector2.Distance(a, c))), cell);
        Vector2 P(int i, int j) => a + (b - a) * (i / (float)n) + (c - a) * (j / (float)n);
        int start = bucket.v.Count;
        var h = new float[n + 1, n + 1];
        // Rows i (from a toward b), columns j (toward c), i + j <= n.
        for (int i = 0; i <= n; i++)
            for (int j = 0; i + j <= n; j++)
            {
                var p = P(i, j);
                h[i, j] = floor(p);
                bucket.v.Add(FloorVertex(p, h[i, j]));
            }
        int Index(int i, int j) => start + i * (n + 1) - i * (i - 1) / 2 + j;

        // How many times finer near the stream (none where the cells are fine already).
        float piece = Vector2.Distance(a, b) / n;
        int r = (int)MathF.Ceiling(MathF.Max(piece, MathF.Max(Vector2.Distance(b, c), Vector2.Distance(a, c)) / n) / TerrainDetail.CellSize);
        float near = detail.StreamHalf + 3f;
        var nearV = new bool[n + 1, n + 1];
        if (r > 1)
            for (int i = 0; i <= n; i++)
                for (int j = 0; i + j <= n; j++) nearV[i, j] = detail.StreamDistance(P(i, j)) < near;
        // Up triangle U(i,j) = (i,j),(i+1,j),(i,j+1), i+j < n; down D(i,j) = (i+1,j),(i+1,j+1),(i,j+1), i+j < n-1.
        bool Up(int i, int j) => r > 1 && i >= 0 && j >= 0 && i + j < n && (nearV[i, j] || nearV[i + 1, j] || nearV[i, j + 1]);
        bool Down(int i, int j) => r > 1 && i >= 0 && j >= 0 && i + j < n - 1 && (nearV[i + 1, j] || nearV[i + 1, j + 1] || nearV[i, j + 1]);
        bool HasDown(int i, int j) => i >= 0 && j >= 0 && i + j < n - 1;

        for (int i = 0; i < n; i++)
            for (int j = 0; i + j < n; j++)
            {
                // Up triangle; its neighbours: across (i,j)-(i+1,j) D(i,j-1), across (i+1,j)-(i,j+1) D(i,j), across (i,j+1)-(i,j) D(i-1,j).
                if (Up(i, j))
                    AddFine(bucket, floor, P(i, j), P(i + 1, j), P(i, j + 1), h[i, j], h[i + 1, j], h[i, j + 1], r,
                            HasDown(i, j - 1) && !Down(i, j - 1), HasDown(i, j) && !Down(i, j), HasDown(i - 1, j) && !Down(i - 1, j));
                else bucket.idx.AddRange([Index(i, j), Index(i + 1, j), Index(i, j + 1)]);
                if (i + j + 1 >= n) continue;
                // Down triangle (i+1,j),(i+1,j+1),(i,j+1); neighbours: U(i+1,j), U(i,j+1), U(i,j).
                if (Down(i, j))
                    AddFine(bucket, floor, P(i + 1, j), P(i + 1, j + 1), P(i, j + 1), h[i + 1, j], h[i + 1, j + 1], h[i, j + 1], r,
                            !Up(i + 1, j), !Up(i, j + 1), !Up(i, j));
                else bucket.idx.AddRange([Index(i + 1, j), Index(i + 1, j + 1), Index(i, j + 1)]);
            }
    }

    /// <summary>A small triangle (A, B, C) cut r x r, heights from the detail; an edge next to an uncut
    /// triangle (snapAB, snapBC, snapCA) keeps that triangle's straight line.</summary>
    private static void AddFine((List<VertexPositionColorTexture> v, List<int> idx) bucket, Func<Vector2, float> floor,
                                Vector2 A, Vector2 B, Vector2 C, float hA, float hB, float hC, int r,
                                bool snapAB, bool snapBC, bool snapCA)
    {
        int start = bucket.v.Count;
        for (int u = 0; u <= r; u++)
            for (int w = 0; u + w <= r; w++)
            {
                var p = A + (B - A) * (u / (float)r) + (C - A) * (w / (float)r);
                float y;
                if (u == 0 && w == 0) y = hA;
                else if (u == r) y = hB;
                else if (w == r) y = hC;
                else if (w == 0 && snapAB) y = MathHelper.Lerp(hA, hB, u / (float)r);
                else if (u == 0 && snapCA) y = MathHelper.Lerp(hA, hC, w / (float)r);
                else if (u + w == r && snapBC) y = MathHelper.Lerp(hB, hC, w / (float)r);
                else y = floor(p);
                bucket.v.Add(FloorVertex(p, y));
            }
        int I(int u, int w) => start + u * (r + 1) - u * (u - 1) / 2 + w;
        for (int u = 0; u < r; u++)
            for (int w = 0; u + w < r; w++)
            {
                bucket.idx.AddRange([I(u, w), I(u + 1, w), I(u, w + 1)]);
                if (u + w + 1 < r) bucket.idx.AddRange([I(u + 1, w), I(u + 1, w + 1), I(u, w + 1)]);
            }
    }

    /// <summary>A little lighter high up, darker low, without washing out.</summary>
    private static float Shade(float h) => MathHelper.Clamp(0.9f + h * 0.0015f, 0.85f, 1.08f);

    public void Draw(GraphicsDevice gd, BasicEffect effect, bool underground = false)
    {
        if (_groups.Count == 0) return;

        var prevRaster = gd.RasterizerState;
        gd.RasterizerState = NoCull;

        effect.World = Matrix.Identity;
        effect.TextureEnabled = true;
        foreach (var group in _groups)
        {
            if (underground && group.Layer != Layer.Underground) continue;   // the surface hidden, under the mountains
            effect.Texture = ProceduralTextures.TerrainTile(group.Terrain);
            gd.SetVertexBuffer(group.Vb);
            gd.Indices = group.Ib;
            foreach (var pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, group.TriCount);
            }
        }

        // Portal boundaries — plain vertex-colored lines, no texture stage.
        if (_portalLines.Length >= 2)
        {
            effect.TextureEnabled = false;
            effect.World = Matrix.Identity;
            foreach (var pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                gd.DrawUserPrimitives(PrimitiveType.LineList,
                    _portalLines, 0, _portalLines.Length / 2);
            }
        }

        gd.RasterizerState = prevRaster;
    }

    private void DisposeGroups()
    {
        foreach (var g in _groups) { g.Vb.Dispose(); g.Ib.Dispose(); }
        _groups.Clear();
    }

    public void Dispose() => DisposeGroups();
}
