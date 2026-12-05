using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Myria.Mono.World;

/// <summary>
/// Draws the water of a valley (world.json "streams" and "lakes") and what stands by it: the stream's
/// flowing water all the way down to the lake, a channel cut into the ground where there is no floor
/// over it (in a village, where it is crossed only at the bridge, and down the mountainside), the
/// lake's surface, the bridges, and the village's fences and woodpiles. Where there is floor, the
/// floor itself has the stream's bed in it (TerrainDetail), so it can be waded.
/// </summary>
public sealed class BrookRenderer
{
    private const float Sample = 1f;            // cross-sections every metre
    private const float WaterDrop = 0.45f;      // water surface below the lower bank
    private const float BedDrop = 1.05f;        // bed below the water surface
    private const float Overlap = 1.6f;         // the channel reaches under the ground past the bank

    private VertexPositionColorTexture[] _channel = [];
    private int[] _channelIdx = [];
    private VertexPositionColorTexture[] _water = [];
    private Vector2[] _waterUv = [];
    private int[] _waterIdx = [];
    private VertexPositionColorTexture[] _lake = [];
    private Vector2[] _lakeUv = [];
    private int[] _lakeIdx = [];
    private static readonly RasterizerState NoCull = new() { CullMode = CullMode.None };

    public void Build(NavMesh mesh, float[] heights)
    {
        var detail = TerrainDetail.For(heights);
        if (detail is null) return;
        var cv = new List<VertexPositionColorTexture>();
        var ci = new List<int>();
        var wv = new List<VertexPositionColorTexture>();
        var wi = new List<int>();
        var uv = new List<Vector2>();
        var waterCol = new Color(215, 230, 245, 185);

        foreach (var brook in mesh.Brooks)
        {
            if (brook.Points.Count < 2) continue;
            float half = brook.Width / 2f;
            var samples = Resample(brook.Points.Select(p => (Vector2)p).ToList());
            // Cross-section, from the left side to the right: offsets from the centre line.
            float[] offs = [half + Overlap, half, half * 0.55f, 0f, -half * 0.55f, -half, -(half + Overlap)];
            float flowed = 0f;
            int prevRow = -1, prevWater = -1;
            for (int s = 0; s < samples.Count; s++)
            {
                var (c, left) = samples[s];
                if (s > 0) flowed += Vector2.Distance(c, samples[s - 1].C);
                if (detail.Lakes.Any(l => l.Contains(c))) { prevRow = prevWater = -1; continue; }   // into the lake
                float bankL = detail.Height(c + left * half), bankR = detail.Height(c - left * half);
                float water = MathF.Min(bankL, bankR) - WaterDrop;

                // A channel only where no floor lies over the water.
                if (!detail.Covers(mesh.FindFaceIndex(c)))
                {
                    int row = cv.Count;
                    for (int k = 0; k < offs.Length; k++)
                    {
                        var p = c + left * offs[k];
                        bool ground = MathF.Abs(offs[k]) >= half - 0.01f;
                        float h = ground ? detail.Height(p) - 0.06f
                                : water - (offs[k] == 0f ? BedDrop : BedDrop * 0.7f);
                        var col = ground ? new Color(104, 84, 60) : offs[k] == 0f ? new Color(74, 70, 62) : new Color(88, 76, 62);
                        cv.Add(new VertexPositionColorTexture(new Vector3(p.X, h, p.Y), col, new Vector2(offs[k] / 1.25f, flowed / 1.25f)));
                    }
                    if (prevRow >= 0)
                        for (int k = 0; k + 1 < offs.Length; k++)
                            ci.AddRange([prevRow + k, row + k, row + k + 1, prevRow + k, row + k + 1, prevRow + k + 1]);
                    prevRow = row;
                }
                else prevRow = -1;

                // Water: a strip at the surface, as wide as the banks (its edges tuck into them).
                int w0 = wv.Count;
                wv.Add(new VertexPositionColorTexture(new Vector3((c + left * half).X, water, (c + left * half).Y), waterCol, Vector2.Zero));
                wv.Add(new VertexPositionColorTexture(new Vector3((c - left * half).X, water, (c - left * half).Y), waterCol, Vector2.Zero));
                uv.Add(new Vector2(0f, flowed / 3f));
                uv.Add(new Vector2(brook.Width / 3f, flowed / 3f));
                if (prevWater >= 0) wi.AddRange([prevWater, w0, w0 + 1, prevWater, w0 + 1, prevWater + 1]);
                prevWater = w0;
            }

            foreach (var bridge in brook.Bridges) AddBridge(cv, ci, detail, bridge, brook.Width);
        }

        // Lakes: a still surface over the lake bed (the bed is the terrain's).
        var lv = new List<VertexPositionColorTexture>();
        var li = new List<int>();
        var luv = new List<Vector2>();
        foreach (var lake in mesh.Lakes)
        {
            var ring = lake.Ring.Select(p => (Vector2)p).ToList();
            var mid = ring.Aggregate(Vector2.Zero, (a, p) => a + p) / ring.Count;
            int m0 = lv.Count;
            var col = new Color(200, 220, 240, 215);
            lv.Add(new VertexPositionColorTexture(new Vector3(mid.X, lake.Level, mid.Y), col, Vector2.Zero));
            luv.Add(mid / 6f);
            foreach (var p in ring)
            {
                var q = mid + (p - mid) * 1.04f;   // a little under the shore
                lv.Add(new VertexPositionColorTexture(new Vector3(q.X, lake.Level, q.Y), col, Vector2.Zero));
                luv.Add(q / 6f);
            }
            for (int k = 0; k < ring.Count; k++) li.AddRange([m0, m0 + 1 + k, m0 + 1 + (k + 1) % ring.Count]);
        }

        AddFences(cv, ci, detail, RoyasValley.Fences(mesh));
        AddWoodpiles(cv, ci, detail, RoyasValley.Woodpiles(mesh));

        _channel = cv.ToArray(); _channelIdx = ci.ToArray();
        _water = wv.ToArray(); _waterIdx = wi.ToArray(); _waterUv = uv.ToArray();
        _lake = lv.ToArray(); _lakeIdx = li.ToArray(); _lakeUv = luv.ToArray();
    }

    /// <summary>Post-and-rail fences round garden patches and the goat pen, with a gap for a gate.</summary>
    private static void AddFences(List<VertexPositionColorTexture> v, List<int> i, TerrainDetail detail, IReadOnlyList<(Vector2 Center, Vector2 Half)> fences)
    {
        var wood = new Color(118, 88, 56);
        foreach (var (c, h) in fences)
        {
            Vector2[] corners = [c + new Vector2(-h.X, -h.Y), c + new Vector2(h.X, -h.Y), c + new Vector2(h.X, h.Y), c + new Vector2(-h.X, h.Y)];
            for (int e = 0; e < 4; e++)
            {
                Vector2 a = corners[e], b = corners[(e + 1) % 4];
                float len = Vector2.Distance(a, b);
                var along = (b - a) / len;
                var across = new Vector2(along.Y, -along.X);
                int posts = Math.Max(2, (int)MathF.Round(len / 1.6f));
                for (int k = 0; k <= posts; k++)
                {
                    if (e == 0 && (k == posts / 2)) continue;   // the gate
                    var p = Vector2.Lerp(a, b, k / (float)posts);
                    float g = detail.Height(p);
                    Box(v, i, p, g + 0.5f, across, along, 0.07f, 0.55f, 0.07f, wood);
                    if (k == posts) break;
                    if (e == 0 && (k == posts / 2 - 1)) continue;
                    var q = Vector2.Lerp(a, b, (k + 1) / (float)posts);
                    var m = (p + q) / 2f;
                    float gm = (g + detail.Height(q)) / 2f;
                    foreach (float y in new[] { 0.45f, 0.85f })
                        Box(v, i, m, gm + y, across, along, 0.04f, 0.035f, len / posts / 2f, wood);
                }
            }
        }
    }

    /// <summary>Firewood stacked high: a row of short log ends, three rows up.</summary>
    private static void AddWoodpiles(List<VertexPositionColorTexture> v, List<int> i, TerrainDetail detail, IReadOnlyList<(Vector2 Spot, bool AlongX)> piles)
    {
        var a = new Color(126, 92, 58); var b = new Color(104, 76, 46);
        foreach (var (spot, alongX) in piles)
        {
            var along = alongX ? Vector2.UnitX : Vector2.UnitY;
            var across = new Vector2(along.Y, -along.X);
            float g = detail.Height(spot);
            for (int row = 0; row < 4; row++)
                for (int k = 0; k < 7; k++)
                {
                    var p = spot + along * ((k - 3f) * 0.42f + (row % 2) * 0.21f);
                    Box(v, i, p, g + 0.2f + row * 0.38f, across, along, 0.45f, 0.18f, 0.19f, (k + row) % 2 == 0 ? a : b);
                }
        }
    }

    /// <summary>The centre line every <see cref="Sample"/> metres, with the left normal (mitred at corners).</summary>
    private static List<(Vector2 C, Vector2 Left)> Resample(List<Vector2> pts)
    {
        var list = new List<(Vector2, Vector2)>();
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            Vector2 a = pts[i], b = pts[i + 1];
            float len = Vector2.Distance(a, b);
            var dir = (b - a) / len;
            int steps = Math.Max(1, (int)MathF.Ceiling(len / Sample));
            for (int k = (i == 0 ? 0 : 1); k <= steps; k++)
            {
                var left = new Vector2(-dir.Y, dir.X);
                if (k == steps && i + 2 < pts.Count)
                {
                    // At a corner: the average of both segments' normals.
                    var next = Vector2.Normalize(pts[i + 2] - b);
                    var avg = left + new Vector2(-next.Y, next.X);
                    if (avg.LengthSquared() > 1e-4f) left = Vector2.Normalize(avg) / MathF.Max(0.5f, Vector2.Dot(Vector2.Normalize(avg), left));
                }
                list.Add((Vector2.Lerp(a, b, k / (float)steps), left));
            }
        }
        return list;
    }

    /// <summary>A plank bridge across the brook: deck, stringers, posts down to the bed and rails.</summary>
    private static void AddBridge(List<VertexPositionColorTexture> v, List<int> i, TerrainDetail detail, Bridge bridge, float brookWidth)
    {
        Vector2 at = bridge.At, along = bridge.Along;
        var across = new Vector2(along.Y, -along.X);
        float half = brookWidth / 2f;
        float length = brookWidth + 3.6f, width = bridge.Width + 0.6f;
        float deck = detail.Deck(bridge);   // where TerrainHeights puts a player on it
        var plankA = new Color(132, 96, 58); var plankB = new Color(116, 84, 50);
        var dark = new Color(84, 60, 36);

        int planks = (int)(length / 0.5f);
        for (int p = 0; p < planks; p++)
        {
            float z = -length / 2f + (p + 0.5f) * (length / planks);
            Box(v, i, at + along * z, deck - 0.09f, across, along, width / 2f, 0.09f, length / planks / 2f - 0.03f, p % 2 == 0 ? plankA : plankB);
        }
        foreach (float x in new[] { -width / 2f + 0.35f, width / 2f - 0.35f })
            Box(v, i, at + across * x, deck - 0.36f, across, along, 0.16f, 0.16f, length / 2f, dark);   // stringers
        foreach (float x in new[] { -width / 2f, width / 2f })
        {
            foreach (float z in new[] { -length / 2f + 0.2f, -half, half, length / 2f - 0.2f })
            {
                float bottom = MathF.Abs(z) <= half + 0.01f ? deck - 2.2f : deck - 0.4f;
                float top = deck + 1.05f;
                Box(v, i, at + across * x + along * z, (top + bottom) / 2f, across, along, 0.12f, (top - bottom) / 2f, 0.12f, dark);
            }
            Box(v, i, at + across * x, deck + 0.95f, across, along, 0.07f, 0.06f, length / 2f - 0.1f, plankB);   // rail
            Box(v, i, at + across * x, deck + 0.5f, across, along, 0.05f, 0.05f, length / 2f - 0.1f, plankB);    // lower rail
        }
    }

    /// <summary>A box centred at (xz, y), turned to the given axes, with half sizes (across, up, along).</summary>
    internal static void Box(List<VertexPositionColorTexture> v, List<int> i, Vector2 xz, float y, Vector2 across, Vector2 along,
                            float hx, float hy, float hz, Color col)
    {
        Vector3 C(float sx, float sy, float sz)
        {
            var p = xz + across * (sx * hx) + along * (sz * hz);
            return new Vector3(p.X, y + sy * hy, p.Y);
        }
        var top = MeshBuilder.Lerp(col, Color.White, 0.15f);
        var side = MeshBuilder.Lerp(col, Color.Black, 0.15f);
        MeshBuilder.AddQuad(v, i, C(-1, 1, -1), C(1, 1, -1), C(1, 1, 1), C(-1, 1, 1), top);
        MeshBuilder.AddQuad(v, i, C(-1, -1, -1), C(-1, -1, 1), C(1, -1, 1), C(1, -1, -1), side);
        MeshBuilder.AddQuad(v, i, C(-1, -1, -1), C(1, -1, -1), C(1, 1, -1), C(-1, 1, -1), col);
        MeshBuilder.AddQuad(v, i, C(1, -1, 1), C(-1, -1, 1), C(-1, 1, 1), C(1, 1, 1), col);
        MeshBuilder.AddQuad(v, i, C(-1, -1, 1), C(-1, -1, -1), C(-1, 1, -1), C(-1, 1, 1), side);
        MeshBuilder.AddQuad(v, i, C(1, -1, -1), C(1, -1, 1), C(1, 1, 1), C(1, 1, -1), side);
    }

    /// <summary>Channel and bridges (opaque), then the water over them, flowing with <paramref name="time"/>.</summary>
    public void Draw(GraphicsDevice gd, BasicEffect effect, float time)
    {
        if (_channelIdx.Length == 0 && _lakeIdx.Length == 0) return;
        var prevRaster = gd.RasterizerState;
        var prevBlend = gd.BlendState;
        var prevDepth = gd.DepthStencilState;
        gd.RasterizerState = NoCull;
        effect.World = Matrix.Identity;
        effect.TextureEnabled = true;
        effect.Texture = ProceduralTextures.Detail;
        if (_channelIdx.Length > 0)
            foreach (var pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _channel, 0, _channel.Length, _channelIdx, 0, _channelIdx.Length / 3);
            }

        if (_waterIdx.Length > 0)
        {
            float flow = time * 0.25f;
            for (int k = 0; k < _water.Length; k++) _water[k].TextureCoordinate = _waterUv[k] - new Vector2(0f, flow);
            gd.BlendState = BlendState.NonPremultiplied;
            gd.DepthStencilState = DepthStencilState.DepthRead;
            effect.Texture = ProceduralTextures.TerrainTile("water");
            foreach (var pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _water, 0, _water.Length, _waterIdx, 0, _waterIdx.Length / 3);
            }
        }
        if (_lakeIdx.Length > 0)
        {
            var drift = new Vector2(MathF.Sin(time * 0.05f), time * 0.02f);
            for (int k = 0; k < _lake.Length; k++) _lake[k].TextureCoordinate = _lakeUv[k] + drift;
            gd.BlendState = BlendState.NonPremultiplied;
            gd.DepthStencilState = DepthStencilState.DepthRead;
            effect.Texture = ProceduralTextures.TerrainTile("water");
            foreach (var pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _lake, 0, _lake.Length, _lakeIdx, 0, _lakeIdx.Length / 3);
            }
        }
        gd.RasterizerState = prevRaster;
        gd.BlendState = prevBlend;
        gd.DepthStencilState = prevDepth;
    }
}
