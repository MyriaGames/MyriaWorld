using Myria.Mono.Lib.Navigation;
using Myria.Mono.Lib.Simulation;
using Myria.Mono.World;
using Xunit;
using Num = System.Numerics.Vector2;
using Xna = Microsoft.Xna.Framework.Vector2;

namespace Myria.Mono.Tests;

/// <summary>Xarra on terraces (Myria.World/tools/xarra-terraces.mjs): the east gate as high as the
/// upper pass, the city falling steeply west in level terraces joined by stairs through retaining
/// walls; a wall across the pass with an open gate in the east, a large wall with a closed gate in
/// the west.</summary>
[Collection("GameData")]
public class XarraTerracesTests
{
    private static readonly NavMesh Mesh = WorldData.LoadNavMesh();
    private static readonly float[] Heights = TerrainHeights.Build(Mesh);
    private static TerrainDetail Detail => TerrainDetail.For(Heights)!;

    private static IEnumerable<int> FacesOf(int roomId) => Enumerable.Range(0, Mesh.Faces.Length).Where(f => Mesh.Faces[f].RoomId == roomId);
    private static Num Centre(int f) => Mesh.Faces[f].VertexIndices.Aggregate(Num.Zero, (s, v) => s + Mesh.Vertices[v]) / Mesh.Faces[f].VertexIndices.Length;
    private static float Ground(Num p) => TerrainHeights.GetHeight(Heights, Mesh, Mesh.FindFaceIndex(p), p.X, p.Y);

    private static bool Walk(Num from, Num to)
    {
        var pos = from;
        int face = Mesh.FindFaceIndex(pos);
        Assert.True(face >= 0, $"start {from} is off the map");
        for (int i = 0; i < 20000 && Num.Distance(pos, to) > 0.5f; i++)
        {
            var step = Movement.Step(Mesh, _ => null, (_, _) => true, null!, pos, face, Num.Normalize(to - pos), 0.05f);
            if (!step.Moved) return false;
            (pos, face) = (step.Position, step.Face);
        }
        return Num.Distance(pos, to) <= 0.5f;
    }

    [Fact]
    public void TheEastGate_StandsAsHighAsTheUpperPass_AndTheCityFallsWest()
    {
        int gate = FacesOf(62).MaxBy(f => Centre(f).X);
        float pass = Ground(Centre(FacesOf(49).Single()));
        Assert.True(MathF.Abs(Mesh.Faces[gate].Level!.Value - pass) < 4f, $"gate {Mesh.Faces[gate].Level} vs pass {pass:0.0}");
        float westGate = Mesh.Faces[FacesOf(59).Single()].Level!.Value;
        Assert.True(Mesh.Faces[gate].Level - westGate > 40f);
        // Every Xarra face is a terrace; going west they only get lower, in the narrow east steeply.
        var xarra = Enumerable.Range(0, Mesh.Faces.Length).Where(f => Mesh.Faces[f].RoomId is >= 50 and <= 63 and not 63).ToList();
        Assert.All(xarra, f => Assert.NotNull(Mesh.Faces[f].Level));
        Assert.True(FacesOf(62).Count() == 2 && FacesOf(61).Count() == 2, "the narrow east in more terraces");
        // A terrace is level.
        var c = Centre(FacesOf(56).Single());
        Assert.Equal(Ground(c), Ground(c + new Num(12, -9)), 2);
    }

    [Fact]
    public void Terraces_AreJoinedByStairs_ThroughRetainingWalls()
    {
        var terraceWalls = Mesh.Walls.Walls.Where(w => w.Kind == Wall.TerraceKind).ToList();
        Assert.True(terraceWalls.Count >= 15);
        Assert.Equal(terraceWalls.Count(w => w.Gates.Count > 0), Detail.Stairs.Count);
        // Up the stairs: from the lower terrace onto the upper one, rising on the way.
        var s = Detail.Stairs.MaxBy(x => x.High - x.Low)!;
        var foot = s.Center + s.IntoLow * (s.Depth + 2f);
        var top = s.Center - s.IntoLow * 2f;
        var footN = new Num(foot.X, foot.Y); var topN = new Num(top.X, top.Y);
        Assert.Equal(s.Low, Ground(footN), 2);
        Assert.Equal(s.High, Ground(topN), 2);
        float half = Ground(new Num(s.Center.X, s.Center.Y) + new Num(s.IntoLow.X, s.IntoLow.Y) * (s.Depth / 2f));
        Assert.InRange(half, s.Low + 1f, s.High - 1f);
        Assert.True(Walk(footN, topN), "up the stairs");
        // Beside the stairs the retaining wall stands in the way.
        var aside = new Num(s.Along.X, s.Along.Y) * (s.Width / 2f + 6f);
        Assert.False(Walk(footN + aside, topN + aside), "up the retaining wall");
    }

    [Fact]
    public void TheCityWalls_AnOpenGateInTheEast_AClosedOneInTheWest()
    {
        var east = Mesh.Walls.Walls.Single(w => w.Name == "Xarra East Wall");
        var west = Mesh.Walls.Walls.Single(w => w.Name == "Xarra West Wall");
        Assert.False(east.IsClosed || west.IsClosed);
        Assert.False(east.Gates.Single().Closed);
        Assert.True(west.Gates.Single().Closed);
        Assert.True(west.Thickness > east.Thickness, "the west wall is the large one");
        // In through the east gate from the pass.
        var g = east.Gates.Single();
        var n = new Num(-g.Along.Y, g.Along.X);
        Assert.True(Walk(g.Center + n * 6f, g.Center - n * 6f) || Walk(g.Center - n * 6f, g.Center + n * 6f), "through the open east gate");
        Assert.False(Walk(g.Center + n * 6f + g.Along * 20f, g.Center - n * 6f + g.Along * 20f), "not through the wall beside it");
        // The closed west gate: nobody walks through it.
        var wg = west.Gates.Single();
        Assert.True(Mesh.Walls.Blocks(wg.Center + new Num(3, 0), wg.Center - new Num(3, 0)));
    }
}
