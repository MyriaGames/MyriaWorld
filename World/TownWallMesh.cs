using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Mono.Lib.Navigation;

namespace Myria.Mono.World;

/// <summary>
/// Plain stone boxes for the town walls (world.json "walls"), used only when the wall models are
/// missing: the walls are solid either way, so they must never be invisible. Same footprint as the
/// collision: the wall body along each solid stretch, a square tower on every corner and gate side.
/// </summary>
public static class TownWallMesh
{
    public const float Height      = 3.5f;
    public const float TowerHeight = 4.6f;
    private static readonly Color Stone = new(128, 124, 116);
    private static readonly Color Top   = new(158, 154, 146);

    public static (VertexPositionColor[] Verts, int[] Idx) Build(NavMesh mesh, float[] heights)
    {
        var verts = new List<VertexPositionColor>();
        var idx   = new List<int>();
        foreach (var wall in mesh.Walls.Walls)
        {
            if (wall.Kind != Wall.TownKind) continue;   // terrace walls are the TerraceRenderer's
            foreach (var s in wall.Segments)
            {
                var a = new Vector2(s.A.X, s.A.Y);
                var b = new Vector2(s.B.X, s.B.Y);
                var along = b - a;
                if (along.LengthSquared() < 1e-4f) continue;
                along.Normalize();
                var side = new Vector2(-along.Y, along.X) * (wall.Thickness / 2f);
                float y = MathF.Min(Ground(mesh, heights, a), Ground(mesh, heights, b));
                Box(verts, idx, [a - side, b - side, b + side, a + side], y, y + Height);
            }
            foreach (var t in wall.Towers)
            {
                var c = new Vector2(t.X, t.Y);
                float h = wall.TowerSize / 2f;
                float y = Ground(mesh, heights, c);
                Box(verts, idx, [c + new Vector2(-h, -h), c + new Vector2(h, -h), c + new Vector2(h, h), c + new Vector2(-h, h)],
                    y, y + TowerHeight);
            }
        }
        return ([.. verts], [.. idx]);
    }

    private static float Ground(NavMesh mesh, float[] heights, Vector2 p)
    {
        int f = mesh.FindFaceIndex(new System.Numerics.Vector2(p.X, p.Y));
        return f >= 0 ? TerrainHeights.GetHeight(heights, mesh, f, p.X, p.Y)
             : TerrainDetail.For(heights)?.Height(p) ?? 0f;   // on the mountains beside the way
    }

    /// <summary>Four sides and a top over the footprint <paramref name="q"/>, drawn from both sides
    /// so the winding never matters.</summary>
    private static void Box(List<VertexPositionColor> verts, List<int> idx, Vector2[] q, float y0, float y1)
    {
        for (int i = 0; i < 4; i++)
        {
            var p = q[i]; var n = q[(i + 1) % 4];
            int k = verts.Count;
            verts.Add(new(new Vector3(p.X, y0, p.Y), Stone));
            verts.Add(new(new Vector3(n.X, y0, n.Y), Stone));
            verts.Add(new(new Vector3(p.X, y1, p.Y), Top));
            verts.Add(new(new Vector3(n.X, y1, n.Y), Top));
            idx.AddRange([k, k + 1, k + 2, k + 1, k + 3, k + 2, k, k + 2, k + 1, k + 1, k + 2, k + 3]);
        }
        int t = verts.Count;
        foreach (var p in q) verts.Add(new(new Vector3(p.X, y1, p.Y), Top));
        idx.AddRange([t, t + 1, t + 2, t, t + 2, t + 3, t, t + 2, t + 1, t, t + 3, t + 2]);
    }
}
