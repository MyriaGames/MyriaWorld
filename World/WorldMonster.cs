using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Lib.Core.Entities.Monsters;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Lib.Monsters;

namespace Myria.Mono.World;

/// <summary>
/// Client-side view of a live monster: a <see cref="SimMonster"/> (gameplay state and behaviour,
/// shared with the Mono realm via Myria.Mono.Lib) plus what only the client needs: a pre-baked
/// local-space mesh, the hit flash and the height above the navmesh plane. The gameplay properties
/// just forward to <see cref="Sim"/>, so callers keep using one object.
/// </summary>
public sealed class WorldMonster
{
    /// <summary>The shared simulation state; the realm runs the same type authoritatively.</summary>
    public SimMonster Sim { get; }

    // ── Gameplay (forwarded to Sim) ───────────────────────────────────────────
    public Monster        Data  => Sim.Data;
    public MonsterAiState State { get => Sim.State; set => Sim.State = value; }

    public bool  IsAlive              => Sim.IsAlive;
    public bool  IsRespawning         => Sim.IsRespawning;
    public float RespawnTimeRemaining => Sim.RespawnTimeRemaining;
    public float Yaw       { get => Sim.Yaw; set => Sim.Yaw = value; }
    public int   SpawnFace => Sim.SpawnFace;

    public float PoisonTimer  { get => Sim.PoisonTimer;  set => Sim.PoisonTimer  = value; }
    public float PoisonTick   { get => Sim.PoisonTick;   set => Sim.PoisonTick   = value; }
    public int   PoisonDamage { get => Sim.PoisonDamage; set => Sim.PoisonDamage = value; }
    public float StunTimer    { get => Sim.StunTimer;    set => Sim.StunTimer    = value; }
    public bool  IsPoisoned => Sim.IsPoisoned;
    public bool  IsStunned  => Sim.IsStunned;

    // ── Spatial (XZ from Sim, height kept here) ───────────────────────────────
    private float _height;
    private readonly float _spawnHeight;

    /// <summary>World position: XZ is the simulation's, Y the height the client keeps for drawing.</summary>
    public Vector3 Position
    {
        get => new(Sim.Position.X, _height, Sim.Position.Y);
        set { Sim.Position = new System.Numerics.Vector2(value.X, value.Z); _height = value.Y; }
    }

    public Vector3 SpawnPosition => new(Sim.SpawnPosition.X, _spawnHeight, Sim.SpawnPosition.Y);

    // ── Client-only ───────────────────────────────────────────────────────────
    /// <summary>Seconds remaining for the white hit-flash overlay. Set externally on damage.</summary>
    public float HitFlashTimer { get; set; }

    public VertexPositionColorTexture[] MeshVerts { get; }
    public int[]                        MeshIdx   { get; }

    /// <summary>A view of a monster the world simulation (WorldSim) owns and advances.</summary>
    public WorldMonster(SimMonster sim, float height)
    {
        Sim          = sim;
        _height      = height;
        _spawnHeight = height;
        (MeshVerts, MeshIdx) = BuildMesh(sim.Data.Type);
    }

    /// <summary>Offline, the local player's id in the world simulation.</summary>
    public const int LocalPlayerId = 0;

    // No Update here: WorldSim advances the monster (Sim); this view only draws it.

    // ── Mesh building ─────────────────────────────────────────────────────────

    private static (VertexPositionColorTexture[], int[]) BuildMesh(MonsterType type)
    {
        var (bright, dark) = ColorsFor(type);
        var verts = new List<VertexPositionColorTexture>();
        var idx   = new List<int>();

        // Body
        MeshBuilder.AddBox(verts, idx,
            new Vector3(-0.35f, 0f,   -0.22f),
            new Vector3( 0.35f, 1.4f,  0.22f),
            bright, dark);
        // Head
        Color headBright = MeshBuilder.Lerp(bright, Color.White, 0.15f);
        Color headDark   = MeshBuilder.Lerp(dark,   Color.Black, 0.1f);
        MeshBuilder.AddBox(verts, idx,
            new Vector3(-0.22f, 1.4f,  -0.22f),
            new Vector3( 0.22f, 1.82f,  0.22f),
            headBright, headDark);

        return ([.. verts], [.. idx]);
    }

    private static (Color bright, Color dark) ColorsFor(MonsterType type) => type switch
    {
        MonsterType.Beast     => (new Color(150, 65,  45),  new Color(100, 40, 25)),
        MonsterType.Spirit    => (new Color(125, 155, 205), new Color(80, 105, 155)),
        MonsterType.Elemental => (new Color(205, 125, 45),  new Color(140, 80,  20)),
        MonsterType.Shadow    => (new Color(80,  45,  105), new Color(50,  28,  68)),
        MonsterType.Undead    => (new Color(88,  108, 72),  new Color(58,  72,  46)),
        MonsterType.Humanoid  => (new Color(155, 115, 80),  new Color(105, 75,  50)),
        _                     => (new Color(120, 80,  80),  new Color(80,  50,  50)),
    };
}
