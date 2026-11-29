using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Mono.Lib.Navigation;

namespace Myria.Mono.World;

/// <summary>
/// Walls for the guild interiors (MP7 slice 3), built once from the navmesh: a full wall along every
/// edge of an interior face that leads nowhere, and a wall with a doorway in the middle along edges
/// shared by two rooms (movement may cross the whole edge; the doorway is how it reads). Interiors
/// are flat (ground height 0, <see cref="TerrainHeights"/>).
/// </summary>
public static class InteriorWalls
{
    public const float Height   = 4.5f;
    public const float DoorWidth = 4f;
    private static readonly Color Wall  = new(120, 92, 64);
    private static readonly Color Upper = new(150, 120, 88);

    public static (VertexPositionColor[] Verts, int[] Idx) Build(NavMesh mesh)
    {
        var verts = new List<VertexPositionColor>();
        var idx   = new List<int>();
        var done  = new HashSet<(int, int)>();
        foreach (var face in mesh.Faces)
        {
            if (!GuildPlots.IsInterior(face)) continue;
            var vi = face.VertexIndices;
            for (int i = 0; i < vi.Length; i++)
            {
                int a = vi[i], b = vi[(i + 1) % vi.Length];
                if (!done.Add((Math.Min(a, b), Math.Max(a, b)))) continue;   // a shared edge once
                var pa = mesh.Vertices[a];
                var pb = mesh.Vertices[b];
                if ((pa - pb).LengthSquared() < 0.01f) continue;
                bool shared = face.Portals.Any(p => (p.VA == a && p.VB == b) || (p.VA == b && p.VB == a));
                if (!shared) Quad(verts, idx, pa, pb);
                else
                {
                    // Two pieces, leaving a doorway in the middle (if the edge is wide enough).
                    float len = System.Numerics.Vector2.Distance(pa, pb);
                    if (len <= DoorWidth + 1f) continue;
                    var dir = System.Numerics.Vector2.Normalize(pb - pa);
                    var mid = (pa + pb) / 2f;
                    Quad(verts, idx, pa, mid - dir * (DoorWidth / 2f));
                    Quad(verts, idx, mid + dir * (DoorWidth / 2f), pb);
                }
            }
        }
        return ([.. verts], [.. idx]);
    }

    private static void Quad(List<VertexPositionColor> verts, List<int> idx, System.Numerics.Vector2 a, System.Numerics.Vector2 b)
    {
        int n = verts.Count;
        verts.Add(new(new Vector3(a.X, 0f, a.Y), Wall));
        verts.Add(new(new Vector3(b.X, 0f, b.Y), Wall));
        verts.Add(new(new Vector3(a.X, Height, a.Y), Upper));
        verts.Add(new(new Vector3(b.X, Height, b.Y), Upper));
        // Both sides, so it shows from inside whatever the edge's winding.
        idx.AddRange([n, n + 1, n + 2, n + 1, n + 3, n + 2, n, n + 2, n + 1, n + 1, n + 2, n + 3]);
    }
}
