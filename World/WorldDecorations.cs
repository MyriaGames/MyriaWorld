using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Myria.Mono.World;

/// <summary>
/// Pre-baked static props (trees, rocks, stumps, mushrooms, roots, mine frames, a well) for each zone.
/// Only ground-snapped props: the old free-standing walls, beams and snow slabs were authored for a
/// flat y=0 layout that no longer exists and floated in the air, so they are gone.
/// Build once in LoadContent; call Draw each frame after the navmesh floor.
/// </summary>
public sealed class WorldDecorations : IDisposable
{
    private VertexBuffer? _vb;
    private IndexBuffer?  _ib;
    private int           _triCount;

    // Set for the duration of Build() so the prop helpers below can ground-snap
    // (or skip) each prop against the actual navmesh/terrain instead of the
    // hardcoded y=0 the zone builders were authored against.
    private static NavMesh? _mesh;
    private static float[]  _heights = [];
    private static bool     _townDressing;

    // ── Public API ────────────────────────────────────────────────────────────

    /// <summary>While building: the scenery models that replace box trees, rocks and the well
    /// (null without Data/models: everything stays boxes).</summary>
    private static SceneryPlacer? _scenery;

    public void Build(GraphicsDevice gd, NavMesh mesh, float[] heights, SceneryPlacer? scenery = null)
    {
        _mesh    = mesh;
        _heights = heights;
        _scenery = scenery;

        var verts = new List<VertexPositionColorTexture>();
        var idx   = new List<int>();

        BuildRoyasValley(verts, idx);
        BuildForestEdge(verts, idx);
        BuildSouthFields(verts, idx);
        BuildEastGate(verts, idx);
        BuildWestMeadow(verts, idx);
        BuildCaveEntrance(verts, idx);
        BuildNuvmitoTrail(verts, idx);
        BuildPlateauPass(verts, idx);
        BuildEchoChamber(verts, idx);
        BuildNuvmitoTurn(verts, idx);
        BuildPlateauSouth2(verts, idx);
        BuildWhisperingWoods(verts, idx);

        _mesh = null;
        _heights = [];
        _scenery = null;

        if (verts.Count == 0) return;

        _triCount = idx.Count / 3;
        _vb = new VertexBuffer(gd, typeof(VertexPositionColorTexture), verts.Count, BufferUsage.WriteOnly);
        _vb.SetData(verts.ToArray());
        _ib = new IndexBuffer(gd, IndexElementSize.ThirtyTwoBits, idx.Count, BufferUsage.WriteOnly);
        _ib.SetData(idx.ToArray());
    }

    /// <summary>
    /// Resolves the ground height for a hardcoded zone-space (x, z) against the actual navmesh.
    /// Returns false when the point falls outside every face (the zone constants pre-date the
    /// current world.json room layout, so some no longer land inside any room) — the caller
    /// should skip that prop rather than draw it floating with no ground beneath it.
    /// </summary>
    private static bool TryGroundY(float x, float z, out float y)
    {
        if (_mesh == null) { y = 0f; return true; }
        int fi = _mesh.FindFaceIndex(new Vector2(x, z));
        var detail = TerrainDetail.For(_heights);
        // A valley is dressed by its own layout (the old zone props predate it), on its ground and
        // on the mountains round it.
        if (_townDressing && detail is not null) { y = detail.Height(new Vector2(x, z)); return true; }
        if (detail?.IsValley(fi) == true) { y = 0f; return false; }
        if (fi < 0) { y = 0f; return false; }
        y = TerrainHeights.GetHeight(_heights, _mesh, fi, x, z);
        return true;
    }

    public void Draw(GraphicsDevice gd, BasicEffect effect)
    {
        if (_vb == null || _ib == null) return;
        gd.SetVertexBuffer(_vb);
        gd.Indices = _ib;
        effect.World = Matrix.Identity;
        foreach (var pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, _triCount);
        }
    }

    public void Dispose()
    {
        _vb?.Dispose();
        _ib?.Dispose();
    }

    // ── Zone builders ─────────────────────────────────────────────────────────

    // Royas' valley: trees along the stream, on the meadows and the mountains, rocks by the water,
    // cairns along the trail.
    private static void BuildRoyasValley(List<VertexPositionColorTexture> v, List<int> i)
    {
        if (_mesh == null) return;
        _townDressing = true;
        foreach (var (kind, spot, size) in RoyasValley.Dressing(_mesh, TerrainDetail.For(_heights)))
        {
            var pos = new Vector3(spot.X, 0f, spot.Y);
            if (kind == "tree") AddTree(v, i, pos, 2.4f * size);
            else if (kind == "rock") AddRock(v, i, pos, size);
            else if (kind == "cairn") AddCairn(v, i, pos);
            else if (TryGroundY(spot.X, spot.Y, out float gy)) _scenery?.Place(kind, new Vector3(spot.X, gy, spot.Y), size);
        }
        _townDressing = false;
    }

    /// <summary>A cairn: three stones stacked, smaller toward the top.</summary>
    private static void AddCairn(List<VertexPositionColorTexture> v, List<int> i, Vector3 pos)
    {
        if (!TryGroundY(pos.X, pos.Z, out float gy)) return;
        float y = gy;
        foreach (float size in new[] { 0.75f, 0.55f, 0.38f })
        {
            var at = new Vector3(pos.X, y, pos.Z);
            if (_scenery?.Place("rock", at, size) != true)
                MeshBuilder.AddBox(v, i, at + new Vector3(-0.5f * size, 0f, -0.45f * size), at + new Vector3(0.5f * size, 0.6f * size, 0.45f * size),
                    new Color(112, 106, 100), new Color(76, 72, 68));
            y += 0.55f * size;
        }
    }

    // Zone 1 – Forest Edge (grass, X[-60,60] Z[-180,-60])
    private static void BuildForestEdge(List<VertexPositionColorTexture> v, List<int> i)
    {
        // Dense irregular grid of trees — leave a loose corridor near x=0 for travel
        (float x, float z, float h)[] trees =
        {
            (-50f, -75f, 3.2f), (-34f, -80f, 2.8f), (-18f, -85f, 3.0f),
            ( 20f, -78f, 2.6f), ( 36f, -82f, 3.1f), ( 50f, -74f, 2.9f),
            (-52f, -98f, 3.5f), (-38f,-100f, 2.7f), (-22f,-108f, 3.3f),
            ( 18f, -95f, 2.9f), ( 38f, -99f, 3.4f), ( 52f, -92f, 2.8f),
            (-48f,-118f, 3.0f), (-30f,-122f, 3.2f), (-12f,-130f, 2.6f),
            ( 14f,-115f, 3.1f), ( 32f,-120f, 2.9f), ( 50f,-112f, 3.3f),
            (-54f,-140f, 3.4f), (-36f,-148f, 2.7f), ( -8f,-142f, 3.0f),
            ( 16f,-135f, 3.2f), ( 42f,-145f, 2.8f), ( 54f,-136f, 3.1f),
            (-46f,-162f, 3.0f), (-26f,-168f, 2.9f), (  2f,-170f, 3.3f),
            ( 22f,-160f, 2.7f), ( 46f,-165f, 3.1f),
        };
        foreach (var (x, z, h) in trees)
            AddTree(v, i, new Vector3(x, 0f, z), h);

        // Log on ground and rocks
        AddRock(v, i, new Vector3(-28f, 0f, -95f),  1.2f);
        AddRock(v, i, new Vector3( 24f, 0f,-138f),  1.0f);
        AddRock(v, i, new Vector3(-10f, 0f,-162f),  1.3f);
        AddStump(v, i, new Vector3(-15f, 0f, -90f));
        AddStump(v, i, new Vector3( 28f, 0f,-160f));
    }

    // Zone 2 – South Fields (dirt, X[-60,60] Z[60,180])
    private static void BuildSouthFields(List<VertexPositionColorTexture> v, List<int> i)
    {
        // Rocks strewn across the dirt field
        AddRock(v, i, new Vector3(-38f, 0f,  80f), 1.5f);
        AddRock(v, i, new Vector3( 30f, 0f,  90f), 1.1f);
        AddRock(v, i, new Vector3(-18f, 0f, 108f), 1.3f);
        AddRock(v, i, new Vector3( 44f, 0f, 115f), 1.0f);
        AddRock(v, i, new Vector3(-46f, 0f, 132f), 1.4f);
        AddRock(v, i, new Vector3( 14f, 0f, 148f), 0.9f);
        AddRock(v, i, new Vector3(-30f, 0f, 165f), 1.2f);
        AddRock(v, i, new Vector3( 48f, 0f, 170f), 1.1f);

        // Stumps
        AddStump(v, i, new Vector3( 12f, 0f,  76f));
        AddStump(v, i, new Vector3(-16f, 0f, 128f));
        AddStump(v, i, new Vector3( 34f, 0f, 162f));

        // Tree line along west and east edges
        float[] treeZ = { 82f, 105f, 128f, 155f, 172f };
        foreach (float z in treeZ)
        {
            AddTree(v, i, new Vector3(-52f, 0f, z), 2.5f);
            AddTree(v, i, new Vector3( 52f, 0f, z), 2.3f);
        }
    }

    // Zone 3 – East Gate (stone, X[60,180] Z[-60,60])
    private static void BuildEastGate(List<VertexPositionColorTexture> v, List<int> i)
    {

        // Rubble / rocks
        AddRock(v, i, new Vector3(118f, 0f, -30f), 1.2f);
        AddRock(v, i, new Vector3(160f, 0f,  28f), 0.9f);
        AddRock(v, i, new Vector3( 90f, 0f,  48f), 1.1f);
    }

    // Zone 4 – West Meadow (grass, X[-180,-60] Z[-60,60])
    private static void BuildWestMeadow(List<VertexPositionColorTexture> v, List<int> i)
    {
        // Scattered trees across the meadow
        (float x, float z, float h)[] trees =
        {
            ( -78f, -44f, 2.8f), ( -78f,  44f, 2.6f),
            ( -96f, -30f, 3.0f), ( -96f,  30f, 2.9f), ( -96f,   0f, 3.2f),
            (-116f, -48f, 2.7f), (-116f,  48f, 2.9f),
            (-134f, -18f, 3.1f), (-134f,  20f, 2.8f), (-134f,   0f, 3.3f),
            (-154f, -40f, 2.9f), (-154f,  38f, 3.0f),
            (-168f,  -8f, 3.2f), (-168f,  10f, 2.7f),
        };
        foreach (var (x, z, h) in trees)
            AddTree(v, i, new Vector3(x, 0f, z), h);

        // Rocks
        AddRock(v, i, new Vector3( -88f, 0f, -28f), 1.1f);
        AddRock(v, i, new Vector3(-148f, 0f,  34f), 1.3f);
        AddRock(v, i, new Vector3(-112f, 0f,   8f), 0.8f);

        // Old well / stone structure at the meadow center
        AddWell(v, i, new Vector3(-120f, 0f, 0f));
    }

    // ── Prop helpers ──────────────────────────────────────────────────────────

    private static void AddTree(List<VertexPositionColorTexture> v, List<int> i,
                                Vector3 pos, float trunkH = 2.4f)
    {
        if (!TryGroundY(pos.X, pos.Z, out float gy)) return;
        pos = new Vector3(pos.X, gy, pos.Z);
        // Off the faces (a valley's mountains) the slope is too steep for the bushes around it.
        if (_scenery?.Place("tree", pos, trunkH / 2.4f, extras: _mesh!.FindFaceIndex(new Vector2(pos.X, pos.Z)) >= 0) == true) return;

        // Trunk
        MeshBuilder.AddBox(v, i,
            pos + new Vector3(-0.22f, 0f,    -0.22f),
            pos + new Vector3( 0.22f, trunkH, 0.22f),
            new Color(90, 55, 25), new Color(62, 38, 14));

        // Lower canopy
        float cy = trunkH * 0.55f;
        MeshBuilder.AddBox(v, i,
            new Vector3(pos.X - 1.35f, pos.Y + cy,        pos.Z - 1.35f),
            new Vector3(pos.X + 1.35f, pos.Y + cy + 1.7f, pos.Z + 1.35f),
            new Color(36, 76, 30), new Color(24, 52, 18));

        // Upper canopy
        MeshBuilder.AddBox(v, i,
            new Vector3(pos.X - 0.85f, pos.Y + cy + 1.4f, pos.Z - 0.85f),
            new Vector3(pos.X + 0.85f, pos.Y + cy + 2.7f, pos.Z + 0.85f),
            new Color(44, 88, 36), new Color(30, 60, 22));
    }

    private static void AddRock(List<VertexPositionColorTexture> v, List<int> i,
                                Vector3 pos, float scale = 1f)
    {
        if (!TryGroundY(pos.X, pos.Z, out float gy)) return;
        pos = new Vector3(pos.X, gy, pos.Z);
        if (_scenery?.Place("rock", pos, scale) == true) return;

        MeshBuilder.AddBox(v, i,
            pos + new Vector3(-0.62f * scale, 0f,            -0.50f * scale),
            pos + new Vector3( 0.62f * scale,  0.68f * scale,  0.50f * scale),
            new Color(102, 97, 92), new Color(68, 64, 60));
        MeshBuilder.AddBox(v, i,
            pos + new Vector3(-0.36f * scale,  0.65f * scale, -0.32f * scale),
            pos + new Vector3( 0.36f * scale,  0.98f * scale,  0.32f * scale),
            new Color(112, 106, 100), new Color(76, 72, 68));
    }

    private static void AddStump(List<VertexPositionColorTexture> v, List<int> i, Vector3 pos)
    {
        if (!TryGroundY(pos.X, pos.Z, out float gy)) return;
        pos = new Vector3(pos.X, gy, pos.Z);
        if (_scenery?.Place("stump", pos) == true) return;

        MeshBuilder.AddBox(v, i,
            pos + new Vector3(-0.42f, 0f,    -0.42f),
            pos + new Vector3( 0.42f, 0.48f,  0.42f),
            new Color(94, 64, 34), new Color(64, 42, 20));
        MeshBuilder.AddBox(v, i,
            pos + new Vector3(-0.48f, 0.46f, -0.48f),
            pos + new Vector3( 0.48f, 0.58f,  0.48f),
            new Color(78, 54, 26), new Color(52, 36, 16));
    }

    // Zone 8 – Echo Chamber (stone, X[-60,60] Z[-420,-300])
    private static void BuildEchoChamber(List<VertexPositionColorTexture> v, List<int> i)
    {
        // Glowing mushroom clusters
        AddMushroom(v, i, new Vector3(-38f, 0f, -318f), 1.4f);
        AddMushroom(v, i, new Vector3(-32f, 0f, -322f), 0.8f);
        AddMushroom(v, i, new Vector3( 42f, 0f, -345f), 1.2f);
        AddMushroom(v, i, new Vector3( 38f, 0f, -350f), 0.7f);
        AddMushroom(v, i, new Vector3(-10f, 0f, -380f), 1.5f);
        AddMushroom(v, i, new Vector3( -5f, 0f, -388f), 0.9f);
        AddMushroom(v, i, new Vector3( 22f, 0f, -408f), 1.1f);

        // Heavy boulder formations
        AddRock(v, i, new Vector3(-44f, 0f, -312f), 2.0f);
        AddRock(v, i, new Vector3( 40f, 0f, -330f), 1.8f);
        AddRock(v, i, new Vector3(-20f, 0f, -365f), 1.6f);
        AddRock(v, i, new Vector3( 32f, 0f, -395f), 1.4f);
        AddRock(v, i, new Vector3(-48f, 0f, -410f), 2.2f);
        AddRock(v, i, new Vector3( 10f, 0f, -415f), 1.0f);

        // Collapsed mine supports — broken frames on the floor
        AddTimber(v, i, new Vector3(-15f, 0f, -335f), 2.4f);
        AddTimber(v, i, new Vector3( 12f, 0f, -395f), 2.2f);

        AddRock(v, i, new Vector3(  0f, 0f, -413f), 2.4f);
    }

    // Zone 9 – Nuvmito Turn (grass, X[300,420] Z[-60,60])
    private static void BuildNuvmitoTurn(List<VertexPositionColorTexture> v, List<int> i)
    {
        // Dramatic viewpoint rock formation at the bend (northeast corner)
        AddRock(v, i, new Vector3(395f, 0f, -46f), 2.8f);
        AddRock(v, i, new Vector3(408f, 0f, -38f), 2.2f);
        AddRock(v, i, new Vector3(400f, 0f, -20f), 1.6f);

        // Scree and boulders along the trail edge
        AddRock(v, i, new Vector3(318f, 0f, -48f), 1.5f);
        AddRock(v, i, new Vector3(348f, 0f,  40f), 1.3f);
        AddRock(v, i, new Vector3(375f, 0f, -30f), 1.0f);
        AddRock(v, i, new Vector3(405f, 0f,  38f), 1.8f);
        AddRock(v, i, new Vector3(415f, 0f,  -8f), 1.2f);

        // Hardy alpine trees (short, wind-battered)
        AddTree(v, i, new Vector3(310f, 0f, -44f), 1.8f);
        AddTree(v, i, new Vector3(330f, 0f,  46f), 2.0f);
        AddTree(v, i, new Vector3(360f, 0f, -50f), 1.6f);

        AddStump(v, i, new Vector3(340f, 0f, -20f));
    }

    // Zone 10 – Plateau South (stone, X[-60,60] Z[300,420])
    private static void BuildPlateauSouth2(List<VertexPositionColorTexture> v, List<int> i)
    {
        AddRock(v, i, new Vector3( 15f, 0f, 341f), 1.8f);

        // Boulders along the pass
        AddRock(v, i, new Vector3(-32f, 0f, 316f), 1.6f);
        AddRock(v, i, new Vector3( 28f, 0f, 328f), 1.2f);
        AddRock(v, i, new Vector3(-18f, 0f, 362f), 1.4f);
        AddRock(v, i, new Vector3( 38f, 0f, 382f), 1.8f);
        AddRock(v, i, new Vector3(-40f, 0f, 405f), 1.5f);
        AddRock(v, i, new Vector3( 12f, 0f, 412f), 1.0f);
    }

    // Zone 11 – Whispering Woods (grass, X[180,300] Z[60,180])
    private static void BuildWhisperingWoods(List<VertexPositionColorTexture> v, List<int> i)
    {
        // Dense old-growth canopy — very tall trees in tight groups
        (float x, float z, float h)[] trees =
        {
            // North edge (entry from Nuvmito Trail)
            (188f,  68f, 4.2f), (198f,  72f, 3.8f), (210f,  66f, 4.5f),
            (226f,  70f, 4.0f), (244f,  68f, 4.3f), (260f,  72f, 3.9f),
            (278f,  66f, 4.6f), (292f,  70f, 4.1f),
            // West edge
            (184f,  90f, 4.4f), (186f, 110f, 4.0f), (184f, 132f, 4.5f),
            (188f, 154f, 3.9f), (186f, 170f, 4.2f),
            // East edge
            (294f,  88f, 4.3f), (296f, 108f, 4.6f), (292f, 130f, 4.0f),
            (296f, 152f, 4.4f), (292f, 170f, 4.1f),
            // Interior clusters (leave central clearing open ~x230-260, z110-145)
            (200f, 100f, 4.2f), (215f,  95f, 3.8f),
            (280f,  98f, 4.0f), (270f, 105f, 4.4f),
            (205f, 160f, 4.3f), (218f, 168f, 3.9f),
            (275f, 162f, 4.5f), (265f, 155f, 4.0f),
            // South edge
            (192f, 175f, 4.0f), (220f, 178f, 4.2f), (248f, 176f, 3.9f),
            (272f, 178f, 4.3f), (292f, 175f, 4.0f),
        };
        foreach (var (x, z, h) in trees)
            AddTree(v, i, new Vector3(x, 0f, z), h);

        // Root ridges around the largest trees
        AddRoots(v, i, new Vector3(210f, 0f,  66f), 1.4f);
        AddRoots(v, i, new Vector3(278f, 0f,  66f), 1.5f);
        AddRoots(v, i, new Vector3(184f, 0f, 132f), 1.3f);
        AddRoots(v, i, new Vector3(296f, 0f, 130f), 1.4f);

        // Stumps
        AddStump(v, i, new Vector3(222f, 0f,  90f));
        AddStump(v, i, new Vector3(270f, 0f, 170f));
        AddStump(v, i, new Vector3(246f, 0f, 108f));
    }

    // Cave mushroom — glowing cyan cap on a pale stem
    private static void AddMushroom(List<VertexPositionColorTexture> v, List<int> i,
                                    Vector3 pos, float scale = 1f)
    {
        if (!TryGroundY(pos.X, pos.Z, out float gy)) return;
        pos = new Vector3(pos.X, gy, pos.Z);

        MeshBuilder.AddBox(v, i,
            pos + new Vector3(-0.10f * scale, 0f,           -0.10f * scale),
            pos + new Vector3( 0.10f * scale,  0.46f * scale, 0.10f * scale),
            new Color(172, 182, 162), new Color(122, 130, 114));
        MeshBuilder.AddBox(v, i,
            pos + new Vector3(-0.36f * scale,  0.38f * scale, -0.36f * scale),
            pos + new Vector3( 0.36f * scale,  0.60f * scale,  0.36f * scale),
            new Color(42, 198, 172), new Color(26, 138, 118));
    }

    // Surface root ridges radiating from a tree base
    private static void AddRoots(List<VertexPositionColorTexture> v, List<int> i,
                                  Vector3 pos, float reach = 1.2f)
    {
        if (!TryGroundY(pos.X, pos.Z, out float gy)) return;
        pos = new Vector3(pos.X, gy, pos.Z);

        float[] angles = { 0f, MathF.PI * 0.5f, MathF.PI, MathF.PI * 1.5f };
        foreach (float a in angles)
        {
            float cx = MathF.Cos(a) * reach * 0.55f;
            float cz = MathF.Sin(a) * reach * 0.55f;
            MeshBuilder.AddBox(v, i,
                new Vector3(pos.X + cx - 0.09f, pos.Y,        pos.Z + cz - 0.09f),
                new Vector3(pos.X + cx + 0.09f, pos.Y + 0.22f, pos.Z + cz + 0.09f),
                new Color(88, 55, 24), new Color(60, 38, 14));
        }
    }

    // Mine support frame — two uprights and a crossbeam spanning ~3.2 u wide
    private static void AddTimber(List<VertexPositionColorTexture> v, List<int> i,
                                  Vector3 pos, float h = 2.8f)
    {
        if (!TryGroundY(pos.X, pos.Z, out float gy)) return;
        pos = new Vector3(pos.X, gy, pos.Z);

        MeshBuilder.AddBox(v, i,
            pos + new Vector3(-1.6f, 0f,    -0.15f),
            pos + new Vector3(-1.3f, h,      0.15f),
            new Color(102, 74, 42), new Color(70, 50, 26));
        MeshBuilder.AddBox(v, i,
            pos + new Vector3( 1.3f, 0f,    -0.15f),
            pos + new Vector3( 1.6f, h,      0.15f),
            new Color(102, 74, 42), new Color(70, 50, 26));
        MeshBuilder.AddBox(v, i,
            pos + new Vector3(-1.65f, h - 0.28f, -0.2f),
            pos + new Vector3( 1.65f, h,           0.2f),
            new Color(90, 64, 34), new Color(62, 44, 22));
    }

    // Zone 5 – Lumina Caves entrance (stone, X[-60,60] Z[-300,-180])
    private static void BuildCaveEntrance(List<VertexPositionColorTexture> v, List<int> i)
    {
        // Mine mouth arch just past the portal (z ≈ -185)
        AddTimber(v, i, new Vector3(0f, 0f, -192f), 3.4f);

        // Two more support frames deeper in
        AddTimber(v, i, new Vector3(-8f,  0f, -228f), 3.0f);
        AddTimber(v, i, new Vector3( 6f,  0f, -264f), 3.0f);

        // Boulder clusters — left wall, right wall, centre
        AddRock(v, i, new Vector3(-42f, 0f, -198f), 1.6f);
        AddRock(v, i, new Vector3(-30f, 0f, -215f), 1.1f);
        AddRock(v, i, new Vector3(-48f, 0f, -248f), 1.8f);
        AddRock(v, i, new Vector3(-20f, 0f, -272f), 1.0f);
        AddRock(v, i, new Vector3( 38f, 0f, -205f), 1.4f);
        AddRock(v, i, new Vector3( 45f, 0f, -235f), 1.2f);
        AddRock(v, i, new Vector3( 30f, 0f, -260f), 1.5f);
        AddRock(v, i, new Vector3( 18f, 0f, -288f), 1.0f);
        AddRock(v, i, new Vector3(-12f, 0f, -290f), 0.9f);

        // Rubble pile at far north wall
        AddRock(v, i, new Vector3(-35f, 0f, -295f), 2.0f);
        AddRock(v, i, new Vector3( 35f, 0f, -295f), 1.8f);
    }

    // Zone 6 – Nuvmito Trail (grass, X[180,300] Z[-60,60])
    private static void BuildNuvmitoTrail(List<VertexPositionColorTexture> v, List<int> i)
    {
        // Dense tree canopy along north and south edges
        (float x, float z, float h)[] trees =
        {
            (192f, -48f, 3.0f), (212f, -52f, 2.8f), (234f, -46f, 3.2f),
            (258f, -50f, 2.9f), (278f, -54f, 3.1f), (295f, -44f, 2.7f),
            (192f,  46f, 3.1f), (215f,  50f, 2.6f), (238f,  48f, 3.3f),
            (260f,  52f, 2.8f), (280f,  46f, 3.0f), (293f,  50f, 2.9f),
            (200f, -28f, 2.5f), (288f, -24f, 2.6f),
            (198f,  30f, 2.7f), (290f,  26f, 2.5f),
        };
        foreach (var (x, z, h) in trees)
            AddTree(v, i, new Vector3(x, 0f, z), h);

        // Rocks along trail edges
        AddRock(v, i, new Vector3(210f, 0f, -18f), 1.1f);
        AddRock(v, i, new Vector3(248f, 0f,  22f), 1.3f);
        AddRock(v, i, new Vector3(270f, 0f, -30f), 0.9f);
        AddRock(v, i, new Vector3(285f, 0f,  10f), 1.2f);

        // Stumps
        AddStump(v, i, new Vector3(256f, 0f, -38f));
        AddStump(v, i, new Vector3(272f, 0f,  34f));
    }

    // Zone 7 – Plateau Pass (stone, X[-60,60] Z[180,300])
    private static void BuildPlateauPass(List<VertexPositionColorTexture> v, List<int> i)
    {

        // Boulders and scree on the pass floor
        AddRock(v, i, new Vector3(-30f, 0f, 196f), 1.5f);
        AddRock(v, i, new Vector3( 24f, 0f, 208f), 1.2f);
        AddRock(v, i, new Vector3(-18f, 0f, 238f), 1.0f);
        AddRock(v, i, new Vector3( 35f, 0f, 258f), 1.4f);
        AddRock(v, i, new Vector3(-28f, 0f, 275f), 1.3f);
        AddRock(v, i, new Vector3( 12f, 0f, 290f), 1.6f);
    }

    private static void AddWell(List<VertexPositionColorTexture> v, List<int> i, Vector3 pos)
    {
        if (!TryGroundY(pos.X, pos.Z, out float gy)) return;
        pos = new Vector3(pos.X, gy, pos.Z);
        if (_scenery?.Place("well", pos, 1f, 0f) == true) return;

        // Stone ring wall — four corner posts
        const float r = 1.0f, wall = 0.25f, h = 0.9f;
        (float dx, float dz)[] corners = { (-r, -r), (r, -r), (r, r), (-r, r) };
        foreach (var (dx, dz) in corners)
        {
            MeshBuilder.AddBox(v, i,
                new Vector3(pos.X + dx - wall, pos.Y, pos.Z + dz - wall),
                new Vector3(pos.X + dx + wall, pos.Y + h, pos.Z + dz + wall),
                new Color(98, 93, 88), new Color(66, 62, 58));
        }
        // Top crossbar support post
        MeshBuilder.AddBox(v, i,
            new Vector3(pos.X - 0.08f, pos.Y + h, pos.Z - r - 0.15f),
            new Vector3(pos.X + 0.08f, pos.Y + h + 1.3f, pos.Z - r + 0.15f),
            new Color(85, 60, 30), new Color(58, 40, 18));
        MeshBuilder.AddBox(v, i,
            new Vector3(pos.X - 0.08f, pos.Y + h, pos.Z + r - 0.15f),
            new Vector3(pos.X + 0.08f, pos.Y + h + 1.3f, pos.Z + r + 0.15f),
            new Color(85, 60, 30), new Color(58, 40, 18));
        // Crossbeam
        MeshBuilder.AddBox(v, i,
            new Vector3(pos.X - 0.1f, pos.Y + h + 1.2f, pos.Z - r - 0.1f),
            new Vector3(pos.X + 0.1f, pos.Y + h + 1.4f, pos.Z + r + 0.1f),
            new Color(88, 62, 32), new Color(60, 42, 20));
    }
}
