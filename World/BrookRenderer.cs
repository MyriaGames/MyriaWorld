using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Myria.Mono.World;

/// <summary>
/// Draws the brooks (world.json "streams") of valley towns: a channel cut into the ground between
/// the banks, water that slowly flows, and the bridges over them. The navmesh has no faces over the
/// water (only the bridge face crosses it), so this is all that is there.
/// </summary>
public sealed class BrookRenderer
{
    private const float Sample = 1f;            // channel cross-sections every metre
    private const float WaterDrop = 0.45f;      // water surface below the lower bank
    private const float BedDrop = 1.05f;        // bed below the water surface
    private const float Overlap = 0.6f;         // the channel reaches under the floor past the bank

    private VertexPositionColorTexture[] _channel = [];
    private int[] _channelIdx = [];
    private VertexPositionColorTexture[] _water = [];
    private Vector2[] _waterUv = [];
    private int[] _waterIdx = [];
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

        foreach (var brook in mesh.Brooks)
        {
            if (brook.Points.Count < 2) continue;
            float half = brook.Width / 2f;
            var samples = Resample(brook.Points.Select(p => (Vector2)p).ToList());
            // Cross-section, from the left (north) side to the right: (offset, depth below surface or NaN for ground).
            float[] offs = [half + Overlap, half, half * 0.55f, 0f, -half * 0.55f, -half, -(half + Overlap)];
            float flowed = 0f;
            for (int s = 0; s < samples.Count; s++)
            {
                var (c, left) = samples[s];
                if (s > 0) flowed += Vector2.Distance(c, samples[s - 1].C);
                float bankL = detail.Height(c + left * half), bankR = detail.Height(c - left * half);
                float water = MathF.Min(bankL, bankR) - WaterDrop;
                int row = cv.Count;
                for (int k = 0; k < offs.Length; k++)
                {
                    var p = c + left * offs[k];
                    bool ground = MathF.Abs(offs[k]) >= half - 0.01f;
                    float h = ground ? detail.Height(p) - 0.04f
                            : water - (offs[k] == 0f ? BedDrop : BedDrop * 0.7f);
                    var col = ground ? new Color(104, 84, 60) : offs[k] == 0f ? new Color(74, 70, 62) : new Color(88, 76, 62);
                    cv.Add(new VertexPositionColorTexture(new Vector3(p.X, h, p.Y), col, new Vector2(offs[k] / 1.25f, flowed / 1.25f)));
                }
                if (s > 0)
                {
                    int prev = row - offs.Length;
                    for (int k = 0; k + 1 < offs.Length; k++)
                        ci.AddRange([prev + k, row + k, row + k + 1, prev + k, row + k + 1, prev + k + 1]);
                }

                // Water: a strip at the surface, as wide as the banks (its edges tuck into them).
                int w0 = wv.Count;
                var waterCol = new Color(215, 230, 245, 185);
                wv.Add(new VertexPositionColorTexture(new Vector3((c + left * half).X, water, (c + left * half).Y), waterCol, Vector2.Zero));
                wv.Add(new VertexPositionColorTexture(new Vector3((c - left * half).X, water, (c - left * half).Y), waterCol, Vector2.Zero));
                uv.Add(new Vector2(0f, flowed / 3f));
                uv.Add(new Vector2(brook.Width / 3f, flowed / 3f));
                if (s > 0) wi.AddRange([w0 - 2, w0, w0 + 1, w0 - 2, w0 + 1, w0 - 1]);
            }

            foreach (var bridge in brook.Bridges) AddBridge(cv, ci, detail, bridge, brook.Width);
        }
        _channel = cv.ToArray(); _channelIdx = ci.ToArray();
        _water = wv.ToArray(); _waterIdx = wi.ToArray(); _waterUv = uv.ToArray();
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
        float deck = MathF.Max(detail.Height(at - along * (half + 1f)), detail.Height(at + along * (half + 1f))) + 0.06f;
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
    private static void Box(List<VertexPositionColorTexture> v, List<int> i, Vector2 xz, float y, Vector2 across, Vector2 along,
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
        if (_channelIdx.Length == 0) return;
        var prevRaster = gd.RasterizerState;
        var prevBlend = gd.BlendState;
        var prevDepth = gd.DepthStencilState;
        gd.RasterizerState = NoCull;
        effect.World = Matrix.Identity;
        effect.TextureEnabled = true;
        effect.Texture = ProceduralTextures.Detail;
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
        gd.RasterizerState = prevRaster;
        gd.BlendState = prevBlend;
        gd.DepthStencilState = prevDepth;
    }
}
