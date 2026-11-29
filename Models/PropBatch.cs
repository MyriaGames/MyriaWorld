using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Myria.Mono.Models;

/// <summary>
/// Static props (trees, rocks, buildings) baked once into world space: every placed model's
/// vertices transformed, lit and appended to one vertex/index buffer per texture, so the whole
/// scenery costs a handful of draw calls.
/// </summary>
public sealed class PropBatch : IDisposable
{
    private sealed class Group
    {
        public required Texture2D Texture;
        public readonly List<VertexPositionColorTexture> Verts = new();
        public readonly List<int> Idx = new();
        public VertexBuffer? Vb; public IndexBuffer? Ib; public int Tris;
    }

    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(-0.4f, 1f, 0.5f));
    private readonly Dictionary<Texture2D, Group> _groups = new();

    public int Count { get; private set; }

    /// <summary>Adds <paramref name="model"/> (textures already created) at <paramref name="world"/>.</summary>
    public void Add(StaticModel model, Matrix world, Color tint)
    {
        var tv = tint.ToVector3();
        foreach (var part in model.Parts)
        {
            if (part.Texture is null || part.Indices.Length == 0) continue;
            if (!_groups.TryGetValue(part.Texture, out var g)) _groups[part.Texture] = g = new Group { Texture = part.Texture };
            // Only the vertices this part uses, renumbered.
            var map = new Dictionary<int, int>();
            foreach (int src in part.Indices)
            {
                if (!map.TryGetValue(src, out int dst))
                {
                    dst = g.Verts.Count;
                    map[src] = dst;
                    var p = Vector3.Transform(model.Positions[src], world);
                    var n = Vector3.TransformNormal(model.Normals[src], world);
                    float len = n.Length();
                    float lit = 0.6f + 0.4f * Math.Max(0f, len > 0f ? Vector3.Dot(n / len, Light) : 1f);
                    g.Verts.Add(new VertexPositionColorTexture(p, new Color(model.BaseColors[src].ToVector3() * tv * lit), model.Uvs[src]));
                }
                g.Idx.Add(dst);
            }
        }
        Count++;
    }

    /// <summary>Uploads the baked geometry; Add after this has no effect until the next Build.</summary>
    public void Build(GraphicsDevice gd)
    {
        foreach (var g in _groups.Values)
        {
            g.Vb?.Dispose(); g.Ib?.Dispose(); g.Vb = null; g.Ib = null;
            if (g.Idx.Count == 0) continue;
            g.Vb = new VertexBuffer(gd, typeof(VertexPositionColorTexture), g.Verts.Count, BufferUsage.WriteOnly);
            g.Vb.SetData(g.Verts.ToArray());
            g.Ib = new IndexBuffer(gd, IndexElementSize.ThirtyTwoBits, g.Idx.Count, BufferUsage.WriteOnly);
            g.Ib.SetData(g.Idx.ToArray());
            g.Tris = g.Idx.Count / 3;
            g.Verts.Clear(); g.Idx.Clear();
        }
    }

    public void Draw(GraphicsDevice gd, BasicEffect effect)
    {
        var oldTex = effect.Texture;
        effect.World = Matrix.Identity;
        foreach (var g in _groups.Values)
        {
            if (g.Vb is null || g.Ib is null) continue;
            effect.Texture = g.Texture;
            gd.SetVertexBuffer(g.Vb);
            gd.Indices = g.Ib;
            foreach (var pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, g.Tris);
            }
        }
        effect.Texture = oldTex;
    }

    public void Dispose()
    {
        foreach (var g in _groups.Values) { g.Vb?.Dispose(); g.Ib?.Dispose(); }
        _groups.Clear();
    }
}
