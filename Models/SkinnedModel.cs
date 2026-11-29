using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SharpGLTF.Schema2;
using GNode = SharpGLTF.Schema2.Node;

namespace Myria.Mono.Models;

/// <summary>
/// The node tree of a glTF file, parents before children, with each node's rest pose. Animations
/// address nodes by name, so one clip drives every model built on the same rig (KayKit's Rig_Medium
/// lists its bones in a different order in every file).
/// </summary>
public sealed class Skeleton
{
    public required string[]     Names  { get; init; }
    public required int[]        Parent { get; init; }   // -1 = a root
    public required Vector3[]    RestT  { get; init; }
    public required Quaternion[] RestR  { get; init; }
    public required Vector3[]    RestS  { get; init; }
    public int Count => Names.Length;

    private Dictionary<string, int>? _index;
    public int IndexOf(string name)
    {
        _index ??= Names.Select((n, i) => (n, i)).GroupBy(x => x.n).ToDictionary(g => g.Key, g => g.First().i);
        return _index.TryGetValue(name, out int i) ? i : -1;
    }

    internal static (Skeleton Skeleton, Dictionary<int, int> ByLogicalIndex) From(ModelRoot root)
    {
        var order = new List<GNode>();
        void Visit(GNode n) { order.Add(n); foreach (var c in n.VisualChildren) Visit(c); }
        foreach (var n in root.LogicalNodes.Where(n => n.VisualParent is null)) Visit(n);

        var byLogical = order.Select((n, i) => (n.LogicalIndex, i)).ToDictionary(x => x.LogicalIndex, x => x.i);
        var t = new Vector3[order.Count]; var r = new Quaternion[order.Count]; var s = new Vector3[order.Count];
        for (int i = 0; i < order.Count; i++)
        {
            var lt = order[i].LocalTransform;
            t[i] = lt.Translation.ToXna(); r[i] = lt.Rotation.ToXna(); s[i] = lt.Scale.ToXna();
        }
        var skeleton = new Skeleton
        {
            Names  = order.Select(n => n.Name ?? "").ToArray(),
            Parent = order.Select(n => n.VisualParent is { } p ? byLogical[p.LogicalIndex] : -1).ToArray(),
            RestT = t, RestR = r, RestS = s,
        };
        return (skeleton, byLogical);
    }
}

/// <summary>One texture's share of a model's triangles.</summary>
public sealed class ModelPart
{
    public required int[]   Indices    { get; init; }
    public byte[]?          ImageBytes { get; init; }   // null: no texture (the base colour alone)
    public Texture2D?       Texture    { get; internal set; }
}

/// <summary>
/// A rigged, skinned glTF character: vertices in bind pose with up to four bone weights each.
/// Loaded without a GraphicsDevice (so tests can read the real files); <see cref="CreateTextures"/>
/// makes the textures once one exists.
/// </summary>
public sealed class SkinnedModel
{
    public required Skeleton    Skeleton    { get; init; }
    public required Matrix[]    InverseBind { get; init; }   // per skeleton node (identity if not a joint)
    public required Vector3[]   Positions   { get; init; }
    public required Vector3[]   Normals     { get; init; }
    public required Vector2[]   Uvs         { get; init; }
    public required Color[]     BaseColors  { get; init; }
    public required int[]       Joints      { get; init; }   // 4 per vertex, skeleton node indices
    public required float[]     Weights     { get; init; }   // 4 per vertex
    public required ModelPart[] Parts       { get; init; }
    /// <summary>Height of the rest pose (feet to top), in the file's units.</summary>
    public float Height { get; internal set; } = 1f;

    public int VertexCount => Positions.Length;

    public void CreateTextures(GraphicsDevice gd) => ModelTextures.Create(gd, Parts);

    public static SkinnedModel Load(string path)
    {
        var root = ModelRoot.Load(path);
        var (skeleton, byLogical) = Skeleton.From(root);
        var inverseBind = Enumerable.Repeat(Matrix.Identity, skeleton.Count).ToArray();

        var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>();
        var col = new List<Color>(); var joints = new List<int>(); var weights = new List<float>();
        var parts = new Dictionary<int, (List<int> Idx, byte[]? Image)>();   // by image logical index (-1 = none)

        foreach (var node in root.LogicalNodes.Where(n => n.Mesh != null && n.Skin != null))
        {
            var skin = node.Skin;
            var jointMap = new int[skin.JointsCount];
            for (int j = 0; j < skin.JointsCount; j++)
            {
                var (joint, ibm) = skin.GetJoint(j);
                jointMap[j] = byLogical[joint.LogicalIndex];
                inverseBind[jointMap[j]] = ibm.ToXna();
            }
            foreach (var prim in node.Mesh.Primitives)
            {
                int start = pos.Count;
                var p = prim.GetVertexAccessor("POSITION").AsVector3Array();
                var n = prim.GetVertexAccessor("NORMAL")?.AsVector3Array();
                var t = prim.GetVertexAccessor("TEXCOORD_0")?.AsVector2Array();
                var j4 = prim.GetVertexAccessor("JOINTS_0").AsVector4Array();
                var w4 = prim.GetVertexAccessor("WEIGHTS_0").AsVector4Array();
                var (color, image, imageIndex) = ModelTextures.MaterialOf(prim.Material);
                for (int v = 0; v < p.Count; v++)
                {
                    pos.Add(p[v].ToXna());
                    nrm.Add(n is null ? Vector3.Up : n[v].ToXna());
                    uv.Add(t is null ? Vector2.Zero : new Vector2(t[v].X, t[v].Y));
                    col.Add(color);
                    var jv = j4[v]; var wv = w4[v];
                    joints.Add(jointMap[(int)jv.X]); joints.Add(jointMap[(int)jv.Y]);
                    joints.Add(jointMap[(int)jv.Z]); joints.Add(jointMap[(int)jv.W]);
                    float sum = wv.X + wv.Y + wv.Z + wv.W; if (sum <= 0f) sum = 1f;
                    weights.Add(wv.X / sum); weights.Add(wv.Y / sum); weights.Add(wv.Z / sum); weights.Add(wv.W / sum);
                }
                if (!parts.TryGetValue(imageIndex, out var part)) parts[imageIndex] = part = (new List<int>(), image);
                foreach (var i in prim.GetIndices()) part.Idx.Add(start + (int)i);
            }
        }

        var model = new SkinnedModel
        {
            Skeleton = skeleton, InverseBind = inverseBind,
            Positions = [.. pos], Normals = [.. nrm], Uvs = [.. uv], BaseColors = [.. col],
            Joints = [.. joints], Weights = [.. weights],
            Parts = parts.Values.Select(x => new ModelPart { Indices = [.. x.Idx], ImageBytes = x.Image }).ToArray(),
        };
        model.Height = MeasureRestHeight(model);
        return model;
    }

    private static float MeasureRestHeight(SkinnedModel model)
    {
        var pose = new Pose(model.Skeleton);
        pose.Reset();
        var skin = pose.SkinMatrices(model.InverseBind);
        float min = float.MaxValue, max = float.MinValue;
        for (int v = 0; v < model.VertexCount; v++)
        {
            var y = Vector3.Transform(model.Positions[v], Pose.Blend(skin, model.Joints, model.Weights, v)).Y;
            min = Math.Min(min, y); max = Math.Max(max, y);
        }
        return max > min ? max - min : 1f;
    }
}

/// <summary>A non-animated glTF model (weapons, props), flattened into one vertex list in model space.</summary>
public sealed class StaticModel
{
    public required Vector3[]   Positions  { get; init; }
    public required Vector3[]   Normals    { get; init; }
    public required Vector2[]   Uvs        { get; init; }
    public required Color[]     BaseColors { get; init; }
    public required ModelPart[] Parts      { get; init; }
    /// <summary>Bounding box corners in model space.</summary>
    public Vector3 Min { get; private init; }
    public Vector3 Max { get; private init; }
    public Vector3 Size => Max - Min;

    public void CreateTextures(GraphicsDevice gd) => ModelTextures.Create(gd, Parts);

    public static StaticModel Load(string path)
    {
        var root = ModelRoot.Load(path);
        var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>(); var col = new List<Color>();
        var parts = new Dictionary<int, (List<int> Idx, byte[]? Image)>();
        foreach (var node in root.LogicalNodes.Where(n => n.Mesh != null))
        {
            var world = node.WorldMatrix.ToXna();
            foreach (var prim in node.Mesh.Primitives)
            {
                int start = pos.Count;
                var p = prim.GetVertexAccessor("POSITION").AsVector3Array();
                var n = prim.GetVertexAccessor("NORMAL")?.AsVector3Array();
                var t = prim.GetVertexAccessor("TEXCOORD_0")?.AsVector2Array();
                var (color, image, imageIndex) = ModelTextures.MaterialOf(prim.Material);
                for (int v = 0; v < p.Count; v++)
                {
                    pos.Add(Vector3.Transform(p[v].ToXna(), world));
                    nrm.Add(Vector3.Normalize(Vector3.TransformNormal(n is null ? Vector3.Up : n[v].ToXna(), world)));
                    uv.Add(t is null ? Vector2.Zero : new Vector2(t[v].X, t[v].Y));
                    col.Add(color);
                }
                if (!parts.TryGetValue(imageIndex, out var part)) parts[imageIndex] = part = (new List<int>(), image);
                foreach (var i in prim.GetIndices()) part.Idx.Add(start + (int)i);
            }
        }
        var min = pos.Count == 0 ? Vector3.Zero : pos.Aggregate(new Vector3(float.MaxValue), Vector3.Min);
        var max = pos.Count == 0 ? Vector3.Zero : pos.Aggregate(new Vector3(float.MinValue), Vector3.Max);
        return new StaticModel
        {
            Positions = [.. pos], Normals = [.. nrm], Uvs = [.. uv], BaseColors = [.. col],
            Parts = parts.Values.Select(x => new ModelPart { Indices = [.. x.Idx], ImageBytes = x.Image }).ToArray(),
            Min = min, Max = max,
        };
    }
}

internal static class ModelTextures
{
    private static Texture2D? _white;

    /// <summary>A material's base colour and texture image (and that image's index, to group by).</summary>
    public static (Color Color, byte[]? Image, int ImageIndex) MaterialOf(Material? material)
    {
        if (material?.FindChannel("BaseColor") is not { } channel) return (Color.White, null, -1);
        // glTF base colours are linear; the effect works in sRGB (textures are already sRGB).
        var c = channel.Color;
        static float Srgb(float v) => MathF.Pow(Math.Clamp(v, 0f, 1f), 1f / 2.2f);
        var color = new Color(Srgb(c.X), Srgb(c.Y), Srgb(c.Z), 1f);
        if (channel.Texture?.PrimaryImage is { } image)
            return (color, image.Content.Content.ToArray(), image.LogicalIndex);
        return (color, null, -1);
    }

    public static void Create(GraphicsDevice gd, ModelPart[] parts)
    {
        foreach (var part in parts)
        {
            if (part.Texture != null) continue;
            if (part.ImageBytes is null)
            {
                if (_white is null) { _white = new Texture2D(gd, 1, 1); _white.SetData([Color.White]); }
                part.Texture = _white;
                continue;
            }
            using var stream = new MemoryStream(part.ImageBytes);
            part.Texture = Texture2D.FromStream(gd, stream);
        }
    }
}

internal static class NumericsExtensions
{
    public static Vector3 ToXna(this System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
    public static Quaternion ToXna(this System.Numerics.Quaternion q) => new(q.X, q.Y, q.Z, q.W);
    public static Matrix ToXna(this System.Numerics.Matrix4x4 m) => new(
        m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24,
        m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44);
}
