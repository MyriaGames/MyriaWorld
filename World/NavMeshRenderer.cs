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
        public required VertexBuffer Vb;
        public required IndexBuffer  Ib;
        public required int          TriCount;
    }

    private readonly List<TerrainGroup> _groups = [];

    // Portal edge lines (CPU array — small enough to not need a VB)
    private VertexPositionColor[] _portalLines = [];

    public void Build(GraphicsDevice gd, NavMesh mesh, float[] heights)
    {
        DisposeGroups();

        // World-space UV so the sampler's wrap addressing tiles the terrain texture
        // at a consistent density regardless of face size.
        const float tile = 3.0f;

        var byTerrain = new Dictionary<string, (List<VertexPositionColorTexture> v, List<int> idx)>();
        (List<VertexPositionColorTexture> v, List<int> idx) Bucket(string terrain)
        {
            if (!byTerrain.TryGetValue(terrain, out var b))
                byTerrain[terrain] = b = (new List<VertexPositionColorTexture>(), new List<int>());
            return b;
        }
        static VertexPositionColorTexture Vertex(float x, float h, float z)
        {
            // Full-brightness vertex color with a subtle height-based shade so the
            // texture itself carries the terrain's hue instead of being darkened by
            // the old flat per-terrain fill color.
            float shade = MathHelper.Clamp(0.92f + h * 0.01f, 0.8f, 1.08f);
            return new VertexPositionColorTexture(new Vector3(x, h, z), new Color(shade, shade, shade), new Vector2(x / tile, z / tile));
        }

        var detail = TerrainDetail.For(heights);
        for (int fi = 0; fi < mesh.Faces.Length; fi++)
        {
            var face = mesh.Faces[fi];
            if (detail?.Covers(fi) == true)
            {
                // Valley ground: each fan triangle cut small, heights from the detail. The bridge's
                // face has no floor: the bridge itself is drawn over the water.
                if (face.Terrain != "bridge") AddDetailed(Bucket(face.Terrain), mesh, face, detail);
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

        // Mountain slopes closing the valley behind a brook town's walls: grass low, rock high.
        foreach (var slope in detail?.Slopes ?? [])
        {
            var p = slope.Points;
            for (int u = 0; u < p.GetLength(0) - 1; u++)
                for (int w = 0; w < p.GetLength(1) - 1; w++)
                {
                    Vector3 a = p[u, w], b = p[u + 1, w], c = p[u + 1, w + 1], d = p[u, w + 1];
                    var bucket = Bucket((a.Y + b.Y + c.Y + d.Y) / 4f > 13f ? "stone" : "grass");
                    int s = bucket.v.Count;
                    foreach (var q in new[] { a, b, c, d }) bucket.v.Add(Vertex(q.X, q.Y, q.Z));
                    bucket.idx.AddRange([s, s + 1, s + 2, s, s + 2, s + 3]);
                }
        }

        foreach (var (terrain, bucket) in byTerrain)
        {
            if (bucket.v.Count == 0) continue;

            var vb = new VertexBuffer(gd, typeof(VertexPositionColorTexture), bucket.v.Count, BufferUsage.WriteOnly);
            vb.SetData(bucket.v.ToArray());
            var ib = new IndexBuffer(gd, IndexElementSize.ThirtyTwoBits, bucket.idx.Count, BufferUsage.WriteOnly);
            ib.SetData(bucket.idx.ToArray());

            _groups.Add(new TerrainGroup { Terrain = terrain, Vb = vb, Ib = ib, TriCount = bucket.idx.Count / 3 });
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
                if (detail != null && (detail.Covers(fi) || detail.Covers(other))) continue;   // none across a valley town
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

    /// <summary>A covered face's floor: every fan triangle cut into TerrainDetail.Subdivisions² pieces,
    /// heights from the detail (the same cut on every triangle, so shared edges line up).</summary>
    private static void AddDetailed((List<VertexPositionColorTexture> v, List<int> idx) bucket, NavMesh mesh, NavFace face, TerrainDetail detail)
    {
        const float tile = 3.0f;
        const int n = TerrainDetail.Subdivisions;
        var idx = face.VertexIndices;
        for (int t = 1; t < idx.Length - 1; t++)
        {
            Vector2 a = mesh.Vertices[idx[0]], b = mesh.Vertices[idx[t]], c = mesh.Vertices[idx[t + 1]];
            int start = bucket.v.Count;
            // Rows i (from a toward b), columns j (toward c): point = a + (b-a)*i/n + (c-a)*j/n, i+j <= n.
            for (int i = 0; i <= n; i++)
                for (int j = 0; i + j <= n; j++)
                {
                    var p = a + (b - a) * (i / (float)n) + (c - a) * (j / (float)n);
                    float h = detail.Height(p);
                    float shade = MathHelper.Clamp(0.92f + h * 0.01f, 0.8f, 1.08f);
                    bucket.v.Add(new VertexPositionColorTexture(new Vector3(p.X, h, p.Y), new Color(shade, shade, shade), p / tile));
                }
            int Index(int i, int j) => start + i * (n + 1) - i * (i - 1) / 2 + j;
            for (int i = 0; i < n; i++)
                for (int j = 0; i + j < n; j++)
                {
                    bucket.idx.AddRange([Index(i, j), Index(i + 1, j), Index(i, j + 1)]);
                    if (i + j + 1 < n) bucket.idx.AddRange([Index(i + 1, j), Index(i + 1, j + 1), Index(i, j + 1)]);
                }
        }
    }

    public void Draw(GraphicsDevice gd, BasicEffect effect)
    {
        if (_groups.Count == 0) return;

        var prevRaster = gd.RasterizerState;
        gd.RasterizerState = NoCull;

        effect.World = Matrix.Identity;
        effect.TextureEnabled = true;
        foreach (var group in _groups)
        {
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
