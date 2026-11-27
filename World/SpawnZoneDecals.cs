using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Mono.Lib.Spawning;

namespace Myria.Mono.World;

/// <summary>
/// Draws the monster-spawn clearings of a <see cref="SpawnZoneLayout"/> as ground decals, so players
/// can see where danger clusters. Rendering only: where the clearings are is decided in Myria.Mono.Lib,
/// identically on client and server.
/// </summary>
public sealed class SpawnZoneDecals : IDisposable
{
    private const int   DecalSegments = 16;
    private const float YOffset       = 0.02f;

    private static readonly RasterizerState NoCull = new() { CullMode = CullMode.None };

    private VertexBuffer? _vb;
    private IndexBuffer?  _ib;
    private int           _triCount;

    public void Build(GraphicsDevice gd, NavMesh mesh, float[] heights, SpawnZoneLayout layout)
    {
        var verts = new List<VertexPositionColorTexture>();
        var idx   = new List<int>();

        foreach (var (fi, zones) in layout.All)
            foreach (var z in zones)
                AddDecal(mesh, heights, fi, z, verts, idx);

        if (verts.Count == 0) return;

        _triCount = idx.Count / 3;
        _vb = new VertexBuffer(gd, typeof(VertexPositionColorTexture), verts.Count, BufferUsage.WriteOnly);
        _vb.SetData(verts.ToArray());
        _ib = new IndexBuffer(gd, IndexElementSize.ThirtyTwoBits, idx.Count, BufferUsage.WriteOnly);
        _ib.SetData(idx.ToArray());
    }

    public void Draw(GraphicsDevice gd, BasicEffect effect)
    {
        if (_vb == null || _ib == null) return;

        var prevRaster = gd.RasterizerState;
        gd.RasterizerState = NoCull;

        effect.World   = Matrix.Identity;
        effect.Texture = ProceduralTextures.Clearing;
        gd.SetVertexBuffer(_vb);
        gd.Indices = _ib;
        foreach (var pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, _triCount);
        }

        gd.RasterizerState = prevRaster;
    }

    public void Dispose()
    {
        _vb?.Dispose();
        _ib?.Dispose();
    }

    private static void AddDecal(NavMesh mesh, float[] heights, int fallbackFace, SpawnZone zone,
        List<VertexPositionColorTexture> verts, List<int> idx)
    {
        int baseV = verts.Count;
        float tile = zone.Radius * 2f / MeshBuilder.TileSize;
        Vector2 center = zone.Center; // System.Numerics -> XNA (implicit)

        // Centre vertex: its UV must match the ring's centre reference point (tile*0.5, tile*0.5),
        // not the origin, or the texture pinches oddly at the middle.
        verts.Add(MakeDecalVertex(mesh, heights, fallbackFace, center, new Vector2(tile * 0.5f)));

        for (int s = 0; s <= DecalSegments; s++)
        {
            float a = MathF.Tau * s / DecalSegments;
            var offset = new Vector2(MathF.Cos(a), MathF.Sin(a)) * zone.Radius;
            var pos    = center + offset;
            var uv     = new Vector2(MathF.Cos(a), MathF.Sin(a)) * (tile * 0.5f) + new Vector2(tile * 0.5f);
            verts.Add(MakeDecalVertex(mesh, heights, fallbackFace, pos, uv));
        }

        for (int s = 0; s < DecalSegments; s++)
        {
            idx.Add(baseV);
            idx.Add(baseV + s + 1);
            idx.Add(baseV + s + 2);
        }
    }

    private static VertexPositionColorTexture MakeDecalVertex(NavMesh mesh, float[] heights,
        int fallbackFace, Vector2 xz, Vector2 uv)
    {
        int fi = mesh.FindFaceIndex(xz);
        if (fi < 0) fi = fallbackFace;
        float y = TerrainHeights.GetHeight(heights, mesh, fi, xz.X, xz.Y) + YOffset;
        return new VertexPositionColorTexture(new Vector3(xz.X, y, xz.Y), Color.White, uv);
    }
}
