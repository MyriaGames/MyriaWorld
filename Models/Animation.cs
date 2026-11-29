using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SharpGLTF.Schema2;

namespace Myria.Mono.Models;

/// <summary>One glTF animation: per node name, keyframed translation, rotation and scale.</summary>
public sealed class AnimationClip
{
    public sealed class Track
    {
        public required string Node { get; init; }
        public float[]? TT; public Vector3[]? TV;
        public float[]? RT; public Quaternion[]? RV;
        public float[]? ST; public Vector3[]? SV;
    }

    public required string  Name     { get; init; }
    public required float   Duration { get; init; }
    public required Track[] Tracks   { get; init; }

    /// <summary>Every animation in a glTF file (KayKit keeps them in files of their own).</summary>
    public static Dictionary<string, AnimationClip> LoadAll(string path)
    {
        var root = ModelRoot.Load(path);
        var clips = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
        foreach (var anim in root.LogicalAnimations)
        {
            var tracks = new Dictionary<string, Track>();
            foreach (var ch in anim.Channels)
            {
                string node = ch.TargetNode?.Name ?? "";
                if (!tracks.TryGetValue(node, out var tr)) tracks[node] = tr = new Track { Node = node };
                switch (ch.TargetNodePath)
                {
                    case PropertyPath.translation:
                        (tr.TT, tr.TV) = Keys(ch.GetTranslationSampler(), v => v.ToXna()); break;
                    case PropertyPath.rotation:
                        (tr.RT, tr.RV) = Keys(ch.GetRotationSampler(), q => q.ToXna()); break;
                    case PropertyPath.scale:
                        (tr.ST, tr.SV) = Keys(ch.GetScaleSampler(), v => v.ToXna()); break;
                }
            }
            var clip = new AnimationClip { Name = anim.Name, Duration = anim.Duration, Tracks = [.. tracks.Values] };
            clips[anim.Name] = clip;
            // Exporters prefix the armature ("CharacterArmature|Idle"): reachable by the bare name too.
            if (anim.Name.Contains('|')) clips.TryAdd(anim.Name[(anim.Name.LastIndexOf('|') + 1)..], clip);
        }
        return clips;
    }

    private static (float[], TOut[]) Keys<TIn, TOut>(IAnimationSampler<TIn> sampler, Func<TIn, TOut> map)
    {
        var keys = sampler.InterpolationMode == AnimationInterpolationMode.CUBICSPLINE
            ? sampler.GetCubicKeys().Select(k => (k.Key, k.Value.Value)).ToList()
            : sampler.GetLinearKeys().ToList();
        return (keys.Select(k => k.Key).ToArray(), keys.Select(k => map(k.Item2)).ToArray());
    }

    internal static T Sample<T>(float[] times, T[] values, float t, Func<T, T, float, T> lerp)
    {
        if (values.Length == 1 || t <= times[0]) return values[0];
        if (t >= times[^1]) return values[^1];
        int hi = Array.BinarySearch(times, t);
        if (hi >= 0) return values[hi];
        hi = ~hi;
        int lo = hi - 1;
        float span = times[hi] - times[lo];
        return lerp(values[lo], values[hi], span > 0f ? (t - times[lo]) / span : 0f);
    }
}

/// <summary>A skeleton's local transforms for one moment, and the skinning matrices from them.</summary>
public sealed class Pose
{
    private readonly Skeleton _sk;
    public readonly Vector3[] T; public readonly Quaternion[] R; public readonly Vector3[] S;
    private readonly Matrix[] _world, _skin;

    public Pose(Skeleton skeleton)
    {
        _sk = skeleton;
        T = new Vector3[skeleton.Count]; R = new Quaternion[skeleton.Count]; S = new Vector3[skeleton.Count];
        _world = new Matrix[skeleton.Count]; _skin = new Matrix[skeleton.Count];
    }

    public void Reset()
    {
        Array.Copy(_sk.RestT, T, T.Length); Array.Copy(_sk.RestR, R, R.Length); Array.Copy(_sk.RestS, S, S.Length);
    }

    /// <summary>Sets the nodes <paramref name="clip"/> animates (bound by <paramref name="binding"/>) at time t.</summary>
    public void Apply(AnimationClip clip, int[] binding, float t)
    {
        for (int i = 0; i < clip.Tracks.Length; i++)
        {
            int b = binding[i];
            if (b < 0) continue;
            var tr = clip.Tracks[i];
            if (tr.TV != null) T[b] = AnimationClip.Sample(tr.TT!, tr.TV, t, Vector3.Lerp);
            if (tr.RV != null) R[b] = AnimationClip.Sample(tr.RT!, tr.RV, t, Quaternion.Slerp);
            if (tr.SV != null) S[b] = AnimationClip.Sample(tr.ST!, tr.SV, t, Vector3.Lerp);
        }
    }

    /// <summary>Moves this pose toward <paramref name="to"/> by w (0 = stay, 1 = become it).</summary>
    public void BlendToward(Pose to, float w)
    {
        for (int i = 0; i < T.Length; i++)
        {
            T[i] = Vector3.Lerp(T[i], to.T[i], w);
            R[i] = Quaternion.Slerp(R[i], to.R[i], w);
            S[i] = Vector3.Lerp(S[i], to.S[i], w);
        }
    }

    /// <summary>The model-space transform of every node (parents come first in the skeleton).</summary>
    public Matrix[] WorldMatrices()
    {
        for (int i = 0; i < T.Length; i++)
        {
            var local = Matrix.CreateScale(S[i]) * Matrix.CreateFromQuaternion(R[i]) * Matrix.CreateTranslation(T[i]);
            int p = _sk.Parent[i];
            _world[i] = p < 0 ? local : local * _world[p];
        }
        return _world;
    }

    public Matrix[] SkinMatrices(Matrix[] inverseBind)
    {
        var world = WorldMatrices();
        for (int i = 0; i < world.Length; i++) _skin[i] = inverseBind[i] * world[i];
        return _skin;
    }

    public Matrix World(int node) => _world[node];

    internal static Matrix Blend(Matrix[] skin, int[] joints, float[] weights, int v)
    {
        int o = v * 4;
        var m = skin[joints[o]] * weights[o];
        if (weights[o + 1] > 0f) m += skin[joints[o + 1]] * weights[o + 1];
        if (weights[o + 2] > 0f) m += skin[joints[o + 2]] * weights[o + 2];
        if (weights[o + 3] > 0f) m += skin[joints[o + 3]] * weights[o + 3];
        return m;
    }
}

/// <summary>
/// One animated instance of a <see cref="SkinnedModel"/>: plays a clip (looping or once, holding the
/// last frame), cross-fades from the previous one, and skins the model on the CPU into vertices for
/// the world's unlit vertex-colour effect, with a simple light baked into the colours.
/// </summary>
public sealed class Animator
{
    public SkinnedModel Model { get; }
    public VertexPositionColorTexture[] Vertices { get; }
    public AnimationClip? Clip { get; private set; }
    public float Time { get; private set; }
    public bool Loop { get; private set; } = true;
    public float Speed { get; private set; } = 1f;
    /// <summary>True once a clip played with loop = false has reached its end.</summary>
    public bool Finished => Clip != null && !Loop && Time >= Clip.Duration;

    private readonly Pose _pose, _fromPose;
    private readonly Dictionary<AnimationClip, int[]> _bindings = new();
    private AnimationClip? _from; private float _fromTime; private bool _fromLoop;
    private float _fade, _fadeLength;

    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(-0.4f, 1f, 0.5f));

    public Animator(SkinnedModel model)
    {
        Model = model;
        Vertices = new VertexPositionColorTexture[model.VertexCount];
        _pose = new Pose(model.Skeleton); _fromPose = new Pose(model.Skeleton);
    }

    /// <summary>Starts <paramref name="clip"/> unless it's already playing (or <paramref name="restart"/>).</summary>
    public void Play(AnimationClip? clip, bool loop = true, float speed = 1f, float fade = 0.15f, bool restart = false, float startAt = 0f)
    {
        if (clip is null) return;
        if (clip == Clip && !restart) { Loop = loop; Speed = speed; return; }
        if (Clip != null && fade > 0f) { _from = Clip; _fromTime = Time; _fromLoop = Loop; _fade = _fadeLength = fade; }
        else _from = null;
        Clip = clip; Loop = loop; Speed = speed; Time = startAt;
    }

    public void Update(float dt)
    {
        if (Clip is null) return;
        Time += dt * Speed;
        if (Loop && Clip.Duration > 0f) Time %= Clip.Duration;
        else Time = Math.Min(Time, Clip.Duration);
        if (_from != null)
        {
            _fromTime += dt;
            if (_fromLoop && _from.Duration > 0f) _fromTime %= _from.Duration;
            _fade -= dt;
            if (_fade <= 0f) _from = null;
        }
    }

    private int[] Binding(AnimationClip clip)
    {
        if (!_bindings.TryGetValue(clip, out var b))
            _bindings[clip] = b = clip.Tracks.Select(t => Model.Skeleton.IndexOf(t.Node)).ToArray();
        return b;
    }

    /// <summary>Computes the current pose (without skinning): enough for <see cref="NodeWorld"/>.</summary>
    public void Evaluate()
    {
        _pose.Reset();
        if (Clip != null) _pose.Apply(Clip, Binding(Clip), Time);
        if (_from != null && _fadeLength > 0f)
        {
            _fromPose.Reset();
            _fromPose.Apply(_from, Binding(_from), _fromTime);
            _fromPose.BlendToward(_pose, 1f - Math.Clamp(_fade / _fadeLength, 0f, 1f));
            Array.Copy(_fromPose.T, _pose.T, _pose.T.Length);
            Array.Copy(_fromPose.R, _pose.R, _pose.R.Length);
            Array.Copy(_fromPose.S, _pose.S, _pose.S.Length);
        }
    }

    /// <summary>Evaluates the pose and skins every vertex; <paramref name="tint"/> multiplies the colours.</summary>
    public void Skin(Color tint)
    {
        Evaluate();
        var skin = _pose.SkinMatrices(Model.InverseBind);
        var m = Model; var tv = tint.ToVector3();
        for (int v = 0; v < m.VertexCount; v++)
        {
            var mat = Pose.Blend(skin, m.Joints, m.Weights, v);
            var p = Vector3.Transform(m.Positions[v], mat);
            var n = Vector3.TransformNormal(m.Normals[v], mat);
            float len = n.Length();
            float lit = 0.6f + 0.4f * Math.Max(0f, len > 0f ? Vector3.Dot(n / len, Light) : 1f);
            Vertices[v] = new VertexPositionColorTexture(p, new Color(m.BaseColors[v].ToVector3() * tv * lit), m.Uvs[v]);
        }
    }

    /// <summary>A node's model-space transform in the last evaluated pose (e.g. a hand slot), or null.</summary>
    public Matrix? NodeWorld(string node)
    {
        int i = Model.Skeleton.IndexOf(node);
        return i < 0 ? null : _pose.World(i);
    }

    /// <summary>Static-model vertices lit the same way (weapons are lit once, in their own space).</summary>
    public static VertexPositionColorTexture[] Bake(StaticModel model, Color tint)
    {
        var tv = tint.ToVector3();
        var verts = new VertexPositionColorTexture[model.Positions.Length];
        for (int v = 0; v < verts.Length; v++)
        {
            float lit = 0.6f + 0.4f * Math.Max(0f, Vector3.Dot(model.Normals[v], Light));
            verts[v] = new VertexPositionColorTexture(model.Positions[v], new Color(model.BaseColors[v].ToVector3() * tv * lit), model.Uvs[v]);
        }
        return verts;
    }
}
