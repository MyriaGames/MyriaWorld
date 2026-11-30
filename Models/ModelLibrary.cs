using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Myria.Mono.Models;

/// <summary>What an entity looks like: a character model, what it holds, its size and colour.</summary>
/// <param name="Clips">Per role (attack, cast, idle, walk, death…) a clip name that beats models.json's
/// general list for this figure: a Barbarian swings two-handed, an Archer draws a bow.</param>
public sealed record AvatarSpec(string Model, string? Right = null, string? Left = null, float Scale = 1f, string? Tint = null,
                                Dictionary<string, string>? Clips = null)
{
    public Color TintColor => Tint is { Length: 6 } hex && int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out int rgb)
        ? new Color((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF) : Color.White;
}

/// <summary>One kind of scenery prop: its model variants and target size.</summary>
public sealed class SceneryKind
{
    public float? Height { get; init; }
    public float? Width  { get; init; }
    public List<string> Extras { get; init; } = [];
    public List<string> Models { get; init; } = [];
}

/// <summary>models.json "scenery": props replacing the box trees, rocks and so on, and the buildings.</summary>
public sealed class SceneryConfig
{
    public Dictionary<string, SceneryKind> Kinds { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Buildings { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public float BuildingWidth { get; init; } = 11f;
    public float Facing { get; init; }
    public int HousesPerTownFace { get; init; }
    /// <summary>Props of kind "dungeon" scattered over each cave/dungeon face.</summary>
    public int DungeonPropsPerFace { get; init; }
    /// <summary>Town walls (world.json "walls"): the straight piece and the tower model, scaled to
    /// the wall's thickness and tower size from the navmesh data.</summary>
    public TownWallModels? TownWall { get; init; }
}

public sealed class TownWallModels
{
    public string Wall  { get; init; } = "";
    public string Tower { get; init; } = "";
}

/// <summary>Data/models/models.json: which model players (by class), NPCs and monsters use.</summary>
public sealed class ModelConfig
{
    public float Height { get; init; } = 1.85f;
    public List<string> Animations { get; init; } = [];
    /// <summary>Per role (idle, walk, run, attack, cast, hit, death) the clip names to try, in order:
    /// first among the model's own animations, then the shared ones (KayKit's files).</summary>
    public Dictionary<string, List<string>> Clips { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, AvatarSpec> Classes { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public AvatarSpec? DefaultClass { get; init; }
    public List<string> Npcs { get; init; } = [];
    public Dictionary<string, AvatarSpec> Monsters { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public SceneryConfig Scenery { get; init; } = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
    };

    public static ModelConfig Parse(string json) => JsonSerializer.Deserialize<ModelConfig>(json, Options) ?? new();

    public AvatarSpec ForClass(string? cls) =>
        cls != null && Classes.TryGetValue(cls, out var s) ? s : DefaultClass ?? new AvatarSpec("Knight");

    /// <summary>A monster's spec by its name key (<c>monster.goblin.name</c> or <c>goblin</c>), or null.</summary>
    public AvatarSpec? ForMonster(string? nameKey) =>
        MonsterKey(nameKey) is { } key && Monsters.TryGetValue(key, out var s) ? s : null;

    /// <summary>A stable pick from the NPC models for an NPC id.</summary>
    public AvatarSpec? ForNpc(string? npcId)
    {
        if (Npcs.Count == 0) return null;
        int h = 17;
        foreach (char ch in npcId ?? "") h = unchecked(h * 31 + ch);
        return new AvatarSpec(Npcs[(int)((uint)h % (uint)Npcs.Count)]);
    }

    public static string? MonsterKey(string? nameKey)
    {
        if (string.IsNullOrEmpty(nameKey)) return null;
        string k = nameKey;
        if (k.StartsWith("monster.", StringComparison.OrdinalIgnoreCase)) k = k[8..];
        if (k.EndsWith(".name", StringComparison.OrdinalIgnoreCase)) k = k[..^5];
        return k;
    }
}

/// <summary>
/// Loads and caches the models of Data/models on first use and makes <see cref="Avatar"/>s from
/// <see cref="AvatarSpec"/>s. Anything missing or broken yields null, and the caller keeps its box.
/// </summary>
public sealed class ModelLibrary
{
    private readonly GraphicsDevice _gd;
    private readonly string _root;
    private readonly Dictionary<string, SkinnedModel?> _characters = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (StaticModel Model, VertexPositionColorTexture[] Verts)?> _props = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AnimationClip> _clips = new(StringComparer.OrdinalIgnoreCase);

    public ModelConfig Config { get; }

    private ModelLibrary(GraphicsDevice gd, string root, ModelConfig config)
    {
        _gd = gd; _root = root; Config = config;
        foreach (var file in config.Animations)
            foreach (var (name, clip) in ClipFile(Path.Combine(root, file))) _clips[name] = clip;
    }

    // ── Parsing caches (CPU only, thread-safe, shared by every library instance) ───────────────
    // Files are parsed once, by whoever asks first: WarmUp on the loading screen's background
    // thread, PreloadInBackground, or a first use. A library instance then only makes textures.

    private sealed record Parsed(SkinnedModel? Model, Dictionary<string, AnimationClip> Clips);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Parsed>> ParsedCharacters = new(StringComparer.OrdinalIgnoreCase);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<StaticModel?>> ParsedScenery = new(StringComparer.OrdinalIgnoreCase);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Dictionary<string, AnimationClip>>> ParsedClipFiles = new(StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, AnimationClip> ClipFile(string path) => ParsedClipFiles.GetOrAdd(Path.GetFullPath(path), p =>
        new Lazy<Dictionary<string, AnimationClip>>(() =>
        {
            try { return AnimationClip.LoadAll(p); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[models] animations {p}: {ex.Message}"); return new(StringComparer.OrdinalIgnoreCase); }
        }, LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    private static StaticModel? SceneryFile(string path) => ParsedScenery.GetOrAdd(Path.GetFullPath(path), p =>
        new Lazy<StaticModel?>(() =>
        {
            try { return File.Exists(p) ? StaticModel.Load(p) : null; }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[models] scenery {p}: {ex.Message}"); return null; }
        }, LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    private static Parsed CharacterFile(string? path) => path is null ? new Parsed(null, new(StringComparer.OrdinalIgnoreCase))
        : ParsedCharacters.GetOrAdd(Path.GetFullPath(path), p => new Lazy<Parsed>(() =>
        {
            try { return new Parsed(SkinnedModel.Load(p), AnimationClip.LoadAll(p)); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[models] character {p}: {ex.Message}"); return new Parsed(null, new(StringComparer.OrdinalIgnoreCase)); }
        }, LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    /// <summary>Parses everything models.json names (shared animations, scenery, every figure) in
    /// parallel. Call it off the main thread while a loading screen spins (it touches no GPU), so the
    /// world screen finds it all parsed and only makes textures. Never throws.</summary>
    public static void WarmUp(string root = "Data/models")
    {
        try
        {
            string json = Path.Combine(root, "models.json");
            if (!File.Exists(json)) return;
            var cfg = ModelConfig.Parse(File.ReadAllText(json));
            var jobs = new List<Action>();
            foreach (var f in cfg.Animations) jobs.Add(() => ClipFile(Path.Combine(root, f)));
            var wallFiles = cfg.Scenery.TownWall is { } tw ? new[] { tw.Wall, tw.Tower } : [];
            foreach (var f in cfg.Scenery.Kinds.Values.SelectMany(k => k.Models).Concat(cfg.Scenery.Buildings.Values)
                         .Concat(wallFiles).Where(f => f.Length > 0).Distinct())
                jobs.Add(() => SceneryFile(Path.Combine(root, f)));
            foreach (var n in FigureNames(cfg)) jobs.Add(() => CharacterFile(ModelPath(root, n)));
            Parallel.ForEach(jobs, job => job());
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[models] warm-up: {ex.Message}"); }
    }

    private static List<string> FigureNames(ModelConfig cfg) =>
        cfg.Classes.Values.Concat(cfg.Monsters.Values).Append(cfg.ForClass(null)).Select(s => s.Model).Concat(cfg.Npcs)
           .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The library for Data/models, or null if there's no models.json (the boxes stay).</summary>
    public static ModelLibrary? TryLoad(GraphicsDevice gd, string root = "Data/models")
    {
        try
        {
            string path = Path.Combine(root, "models.json");
            if (!File.Exists(path)) return null;
            return new ModelLibrary(gd, root, ModelConfig.Parse(File.ReadAllText(path)));
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[models] {ex.Message}"); return null; }
    }

    /// <summary>The shared clip for a role (models.json "clips"), or null.</summary>
    public AnimationClip? Clip(string role) => Clip(role, null);

    /// <summary>The clip for a role: the figure's own choice (<paramref name="overrides"/>), else the
    /// first of the role's candidate names among <paramref name="own"/> (the model's own animations),
    /// else among the shared clips.</summary>
    public AnimationClip? Clip(string role, IReadOnlyDictionary<string, AnimationClip>? own,
                               IReadOnlyDictionary<string, string>? overrides = null)
    {
        if (overrides != null && overrides.TryGetValue(role, out var pick))
        {
            if (own != null && own.TryGetValue(pick, out var mine)) return mine;
            if (_clips.TryGetValue(pick, out var shared)) return shared;
        }
        if (!Config.Clips.TryGetValue(role, out var names)) return null;
        if (own != null) foreach (var n in names) if (own.TryGetValue(n, out var c)) return c;
        foreach (var n in names) if (_clips.TryGetValue(n, out var c)) return c;
        return null;
    }

    public Avatar? Create(AvatarSpec? spec)
    {
        if (spec is null || Character(spec.Model) is not { } model) return null;
        return new Avatar(this, model, OwnClips(spec.Model), spec.Clips, Prop(spec.Right), Prop(spec.Left),
                          Config.Height * spec.Scale / model.Height, spec.TintColor);
    }

    /// <summary>A character model's file: a bare name is characters/&lt;name&gt;.glb (KayKit); a path
    /// like monsters/big_Dino is relative to Data/models (.glb, else .gltf).</summary>
    private string? ModelPath(string name) => ModelPath(_root, name);

    private static string? ModelPath(string root, string name)
    {
        string baseName = name.Contains('/') ? Path.Combine(root, name) : Path.Combine(root, "characters", name);
        foreach (var ext in new[] { ".glb", ".gltf" })
            if (File.Exists(baseName + ext)) return baseName + ext;
        return null;
    }

    private Parsed Parse(string name) => CharacterFile(ModelPath(name));

    /// <summary>Parses every character model models.json names (classes, NPCs, monsters) on background
    /// threads, so a monster walking into view for the first time doesn't stall a frame for the file
    /// (50-600 ms each). Textures are still made on the main thread when a model is first used.</summary>
    public Task PreloadInBackground()
    {
        var names = FigureNames(Config);
        return Task.Run(() => Parallel.ForEach(names, n => Parse(n)));
    }

    private SkinnedModel? Character(string name)
    {
        if (_characters.TryGetValue(name, out var cached)) return cached;
        var model = Parse(name).Model;
        try { model?.CreateTextures(_gd); }   // main thread: the GraphicsDevice isn't thread-safe
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[models] textures {name}: {ex.Message}"); model = null; }
        return _characters[name] = model;
    }

    /// <summary>The animations inside a character's own file (Quaternius monsters bring theirs).</summary>
    private Dictionary<string, AnimationClip> OwnClips(string name) => Parse(name).Clips;

    private readonly Dictionary<string, StaticModel?> _scenery = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A scenery model by path under Data/models (e.g. <c>nature/Tree_1_A_Color1.gltf</c>,
    /// <c>buildings/house.glb</c>) with its textures created, or null if missing/broken.</summary>
    public StaticModel? Scenery(string relativePath)
    {
        if (_scenery.TryGetValue(relativePath, out var cached)) return cached;
        var model = SceneryFile(Path.Combine(_root, relativePath));
        try { model?.CreateTextures(_gd); }   // main thread
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[models] scenery textures {relativePath}: {ex.Message}"); model = null; }
        return _scenery[relativePath] = model;
    }

    private (StaticModel Model, VertexPositionColorTexture[] Verts)? Prop(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (_props.TryGetValue(name, out var cached)) return cached;
        (StaticModel, VertexPositionColorTexture[])? prop = null;
        try
        {
            var model = StaticModel.Load(Path.Combine(_root, "weapons", name + ".gltf"));
            model.CreateTextures(_gd);
            prop = (model, Animator.Bake(model, Color.White));
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[models] prop {name}: {ex.Message}"); }
        return _props[name] = prop;
    }
}

/// <summary>
/// An animated figure in the world: picks idle / walk / run from how fast it moves, plays attack,
/// cast and hit once over that, and death to the end (held). Drawn with the world's effect.
/// </summary>
public sealed class Avatar
{
    private readonly ModelLibrary _lib;
    private readonly IReadOnlyDictionary<string, AnimationClip> _own;
    private readonly IReadOnlyDictionary<string, string>? _overrides;
    private readonly Animator _anim;
    private readonly (StaticModel Model, VertexPositionColorTexture[] Verts)? _right, _left;
    private readonly float _scale;
    private readonly Color _tint;
    private Vector3? _lastPos;
    private float _speed;
    private bool _action;   // a one-shot clip (attack, cast, hit) is playing
    private bool _dead;

    public const float RunSpeed = 3.2f;

    internal Avatar(ModelLibrary lib, SkinnedModel model, IReadOnlyDictionary<string, AnimationClip> ownClips,
                    IReadOnlyDictionary<string, string>? overrides,
                    (StaticModel, VertexPositionColorTexture[])? right, (StaticModel, VertexPositionColorTexture[])? left,
                    float scale, Color tint)
    {
        _lib = lib; _own = ownClips; _overrides = overrides; _anim = new Animator(model); _right = right; _left = left; _scale = scale; _tint = tint;
        _anim.Play(Clip("idle"), fade: 0f, startAt: Random.Shared.NextSingle() * 1.5f);
    }

    private AnimationClip? Clip(string role) => _lib.Clip(role, _own, _overrides);

    /// <summary>Height of the figure in the world.</summary>
    public float Height => _anim.Model.Height * _scale;

    public void Attack() => OneShot("attack", 1.6f);
    public void Cast()   => OneShot("cast", 1.4f);
    public void Hit()    { if (!_action) OneShot("hit", 1.2f); }

    private void OneShot(string role, float speed)
    {
        if (_dead || Clip(role) is not { } clip) return;
        _anim.Play(clip, loop: false, speed: speed, fade: 0.08f, restart: true);
        _action = true;
    }

    /// <summary>Advances the animation; <paramref name="position"/> gives the movement speed.</summary>
    public void Update(float dt, Vector3 position, bool dead = false)
    {
        if (dt > 0f && _lastPos is { } last)
        {
            var d = position - last; d.Y = 0f;
            float speed = d.Length() / dt;
            if (speed > 30f) speed = 0f;                       // a teleport, not a run
            _speed = MathHelper.Lerp(_speed, speed, Math.Min(1f, dt * 10f));
        }
        _lastPos = position;

        if (dead)
        {
            if (!_dead) { _dead = true; _action = false; _anim.Play(Clip("death"), loop: false, fade: 0.1f); }
        }
        else
        {
            if (_dead) { _dead = false; _anim.Play(Clip("idle"), fade: 0f, restart: true); }
            if (_action && _anim.Finished) _action = false;
            if (!_action)
            {
                if (_speed > RunSpeed)      _anim.Play(Clip("run"),  speed: Math.Clamp(_speed / 5.5f, 0.7f, 1.6f));
                else if (_speed > 0.4f)     _anim.Play(Clip("walk"), speed: Math.Clamp(_speed / 2f, 0.6f, 1.6f));
                else                        _anim.Play(Clip("idle"));
            }
        }
        _anim.Update(dt);
    }

    /// <summary>The figure's model-to-world transform at a spot, facing <paramref name="yaw"/>.</summary>
    public Matrix WorldAt(Vector3 position, float yaw) =>
        Matrix.CreateScale(_scale) * Matrix.CreateRotationY(yaw) * Matrix.CreateTranslation(position);

    private bool _skinned;

    /// <summary>Skins and draws the figure (and what it holds) with <paramref name="effect"/>'s textured
    /// vertex-colour setup. <paramref name="overlay"/> (if set) draws it once more flat in that colour.
    /// <paramref name="reskin"/> false reuses the last skinned pose (far figures every other frame).</summary>
    public void Draw(GraphicsDevice gd, BasicEffect effect, Matrix world, Color? overlay = null, bool reskin = true)
    {
        if (reskin || !_skinned) { _anim.Skin(_tint); _skinned = true; }
        var verts = _anim.Vertices;
        foreach (var part in _anim.Model.Parts)
            DrawMesh(gd, effect, world, verts, part.Indices, part.Texture);
        if (_right is { } r && _anim.NodeWorld("handslot.r") is { } rh)
            foreach (var part in r.Model.Parts) DrawMesh(gd, effect, rh * world, r.Verts, part.Indices, part.Texture);
        if (_left is { } l && _anim.NodeWorld("handslot.l") is { } lh)
            foreach (var part in l.Model.Parts) DrawMesh(gd, effect, lh * world, l.Verts, part.Indices, part.Texture);

        if (overlay is { } col && col.A > 0)
        {
            var flat = new VertexPositionColor[verts.Length];
            for (int i = 0; i < verts.Length; i++) flat[i] = new VertexPositionColor(verts[i].Position, col);
            bool tex = effect.TextureEnabled;
            effect.TextureEnabled = false;
            var blend = gd.BlendState;
            gd.BlendState = BlendState.Additive;
            effect.World = world;
            foreach (var part in _anim.Model.Parts)
                foreach (var pass in effect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, flat, 0, flat.Length, part.Indices, 0, part.Indices.Length / 3);
                }
            gd.BlendState = blend;
            effect.TextureEnabled = tex;
        }
    }

    private static void DrawMesh(GraphicsDevice gd, BasicEffect effect, Matrix world,
                                 VertexPositionColorTexture[] verts, int[] indices, Texture2D? texture)
    {
        if (indices.Length == 0) return;
        var oldTex = effect.Texture;
        if (texture != null) effect.Texture = texture;
        effect.World = world;
        foreach (var pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, verts, 0, verts.Length, indices, 0, indices.Length / 3);
        }
        effect.Texture = oldTex;
    }
}
