using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Mono.Lib.Navigation;

namespace Myria.Mono.World;

/// <summary>
/// The stonework of a town on terraces (Xarra) and of its gates: a retaining wall with a parapet
/// along every terrace wall (world.json "walls", kind "terrace"), stairs of stone steps down its open
/// gates onto the lower terrace with low side walls and an arch at their top, and an arch over every
/// town wall's gate, a closed one shut with wooden doors. Heights from <see cref="TerrainDetail"/>.
/// The town walls themselves are SceneryPlacer's models.
/// </summary>
public sealed class TerraceRenderer
{
    private VertexPositionColorTexture[] _verts = [];
    private int[] _idx = [];
    private static readonly RasterizerState NoCull = new() { CullMode = CullMode.None };

    private static readonly Color Stone = new(158, 148, 132), StoneDark = new(128, 120, 108), Step = new(170, 160, 142),
                                  Wood = new(104, 74, 44), Iron = new(70, 68, 66);

    public void Build(NavMesh mesh, float[] heights)
    {
        var detail = TerrainDetail.For(heights);
        if (detail is null) return;
        var v = new List<VertexPositionColorTexture>();
        var i = new List<int>();
        float LevelAt(Vector2 p)
        {
            int f = mesh.FindFaceIndex(p);
            return f >= 0 && mesh.Faces[f].Level is { } l ? l : detail.Height(p);
        }

        foreach (var wall in mesh.Walls.Walls)
        {
            if (wall.Kind == Wall.TerraceKind)
            {
                // The retaining wall: from below the lower terrace up to a parapet over the upper one.
                foreach (var seg in wall.Segments)
                {
                    Vector2 a = seg.A, b = seg.B;
                    float len = Vector2.Distance(a, b);
                    if (len < 0.05f) continue;
                    var along = (b - a) / len;
                    var n = new Vector2(-along.Y, along.X);
                    var mid = (a + b) / 2f;
                    float h1 = LevelAt(mid + n * 1.5f), h2 = LevelAt(mid - n * 1.5f);
                    float lo = MathF.Min(h1, h2), hi = MathF.Max(h1, h2);
                    float bottom = lo - 0.4f, top = hi + 0.9f;
                    BrookRenderer.Box(v, i, mid, (bottom + top) / 2f, n, along, wall.Thickness / 2f, (top - bottom) / 2f, len / 2f, Stone);
                    BrookRenderer.Box(v, i, mid, top + 0.08f, n, along, wall.Thickness / 2f + 0.08f, 0.08f, len / 2f, StoneDark);   // coping
                }
                continue;
            }
            // A town wall's gates: an arch over each; a closed one with its doors shut.
            foreach (var g in wall.Gates)
            {
                Vector2 c = g.Center, along = g.Along, n = new(-along.Y, along.X);
                float ground = detail.Height(c);
                float span = g.Width / 2f + wall.TowerSize / 2f;
                float archY = ground + 7f + wall.Thickness;
                BrookRenderer.Box(v, i, c, archY, n, along, wall.Thickness / 2f + 0.2f, 0.9f, span, Stone);
                BrookRenderer.Box(v, i, c, archY + 1.2f, n, along, wall.Thickness / 2f + 0.3f, 0.3f, span + 0.4f, StoneDark);
                for (int k = -2; k <= 2; k++)   // the rounded underside, in steps
                {
                    float x = k * g.Width / 5f, drop = (1f - MathF.Cos(k / 2.5f * MathF.PI / 2f)) * 1.6f;
                    BrookRenderer.Box(v, i, c + along * x, archY - 0.9f - (1.6f - drop) / 2f, n, along, wall.Thickness / 2f, (1.6f - drop) / 2f + 0.01f, g.Width / 10f, Stone);
                }
                if (g.Closed)
                {
                    float doorTop = archY - 0.9f - 1.6f;
                    float h = doorTop - ground;
                    foreach (int side in new[] { -1, 1 })
                    {
                        var at = c + along * (side * g.Width / 4f);
                        BrookRenderer.Box(v, i, at, ground + h / 2f, n, along, 0.25f, h / 2f, g.Width / 4f - 0.05f, Wood);
                        foreach (float y in new[] { 0.25f, 0.75f })   // iron bands
                            BrookRenderer.Box(v, i, at, ground + h * y, n, along, 0.3f, 0.12f, g.Width / 4f - 0.05f, Iron);
                    }
                }
            }
        }

        // Stairs: steps from the wall's line down onto the lower terrace, side walls, an arch at the top.
        foreach (var s in detail.Stairs)
        {
            int steps = Math.Max(2, (int)MathF.Ceiling((s.High - s.Low) / 0.32f));
            float rise = (s.High - s.Low) / steps, tread = s.Depth / steps;
            for (int k = 0; k < steps; k++)
            {
                float top = s.High - k * rise, bottom = s.Low - 0.2f;
                var at = s.Center + s.IntoLow * ((k + 0.5f) * tread);
                BrookRenderer.Box(v, i, at, (top + bottom) / 2f, s.IntoLow, s.Along, tread / 2f + 0.01f, (top - bottom) / 2f, s.Width / 2f, k % 2 == 0 ? Step : Stone);
                foreach (int side in new[] { -1, 1 })
                {
                    var wallAt = at + s.Along * (side * (s.Width / 2f + 0.3f));
                    float wTop = top + 0.85f;
                    BrookRenderer.Box(v, i, wallAt, (wTop + bottom) / 2f, s.IntoLow, s.Along, tread / 2f + 0.01f, (wTop - bottom) / 2f, 0.3f, StoneDark);
                }
            }
            // The arch, standing on the upper terrace at the top of the stairs.
            var archAt = s.Center - s.IntoLow * 0.7f;
            float baseY = s.High, height = 4.4f;
            foreach (int side in new[] { -1, 1 })
                BrookRenderer.Box(v, i, archAt + s.Along * (side * (s.Width / 2f + 0.45f)), baseY + height / 2f, s.IntoLow, s.Along, 0.45f, height / 2f, 0.45f, Stone);
            BrookRenderer.Box(v, i, archAt, baseY + height + 0.4f, s.IntoLow, s.Along, 0.5f, 0.4f, s.Width / 2f + 0.95f, Stone);
            BrookRenderer.Box(v, i, archAt, baseY + height + 1.0f, s.IntoLow, s.Along, 0.55f, 0.2f, s.Width / 2f + 1.1f, StoneDark);
            for (int k = -2; k <= 2; k++)
            {
                float x = k * s.Width / 5f, drop = (1f - MathF.Cos(k / 2.5f * MathF.PI / 2f)) * 1.1f;
                BrookRenderer.Box(v, i, archAt + s.Along * x, baseY + height - (1.1f - drop) / 2f, s.IntoLow, s.Along, 0.4f, (1.1f - drop) / 2f + 0.01f, s.Width / 10f, Stone);
            }
        }

        _verts = v.ToArray();
        _idx = i.ToArray();
    }

    public void Draw(GraphicsDevice gd, BasicEffect effect)
    {
        if (_idx.Length == 0) return;
        var prev = gd.RasterizerState;
        gd.RasterizerState = NoCull;
        effect.World = Matrix.Identity;
        effect.TextureEnabled = true;
        effect.Texture = ProceduralTextures.Detail;
        foreach (var pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _verts, 0, _verts.Length, _idx, 0, _idx.Length / 3);
        }
        gd.RasterizerState = prev;
    }
}
