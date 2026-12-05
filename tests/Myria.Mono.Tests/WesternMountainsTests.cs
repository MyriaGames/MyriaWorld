using Myria.Mono.Lib.Navigation;
using Myria.Mono.Lib.Simulation;
using Myria.Mono.World;
using Xunit;
using Num = System.Numerics.Vector2;
using Xna = Microsoft.Xna.Framework.Vector2;

namespace Myria.Mono.Tests;

/// <summary>The western mountains (Myria.World/tools/western-slopes.mjs): from Novmito's bend the
/// trail climbs steeply to Hydea, high up in a saddle between the mountains; the mountain pass runs
/// south from Hydea along the mountainside about half way up; between the valley and the pass, the
/// slopes, Selvra and Kharvel, with a cliff below the pass; the caves under the mountain.</summary>
[Collection("GameData")]
public class WesternMountainsTests
{
    private static readonly NavMesh Mesh = WorldData.LoadNavMesh();
    private static readonly float[] Heights = TerrainHeights.Build(Mesh);
    private static TerrainDetail Detail => TerrainDetail.For(Heights)!;

    private static int FaceOf(int roomId) => Enumerable.Range(0, Mesh.Faces.Length).First(f => Mesh.Faces[f].RoomId == roomId);
    private static int FaceNamed(string name) => Enumerable.Range(0, Mesh.Faces.Length).First(f => Mesh.Faces[f].RoomName.Trim() == name);
    private static Num Centre(int f) => Mesh.Faces[f].VertexIndices.Aggregate(Num.Zero, (s, v) => s + Mesh.Vertices[v]) / Mesh.Faces[f].VertexIndices.Length;
    private static float Ground(int f) { var c = Centre(f); return TerrainHeights.GetHeight(Heights, Mesh, f, c.X, c.Y); }
    private static float Room(int roomId) => Ground(FaceOf(roomId));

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
    public void FromTheBend_TheTrailClimbsSteeply_ToHydea()
    {
        float bend = Room(5), climb = Room(6), steep = Room(7), hydea = Room(9);
        Assert.True(climb > bend + 5f && steep > climb + 12f && hydea > steep + 8f,
                    $"bend {bend:0.0}, room 6 {climb:0.0}, room 7 {steep:0.0}, Hydea {hydea:0.0}");
        Assert.True(hydea - Detail.Floor(new Xna(-10, 2)) > 50f, "Hydea stands high above Royas");
    }

    [Fact]
    public void Hydea_LiesInASaddle_BetweenHigherMountains()
    {
        float hydea = Room(9);
        Assert.Equal(-1, Mesh.FindFaceIndex(new Num(-660, 690)));
        Assert.Equal(-1, Mesh.FindFaceIndex(new Num(-350, 690)));
        Assert.True(Detail.Height(new Xna(-660, 690)) > hydea + 20f, "mountains north-west of Hydea, by the mines");
        Assert.True(Detail.Height(new Xna(-350, 690)) > hydea + 15f, "mountains north-east of Hydea, by the mines");
        Assert.True(Detail.Height(new Xna(-760, 420)) > hydea + 25f, "mountains west of Hydea");
    }

    [Fact]
    public void ThePass_RunsAlongTheMountainside_AboutHalfWayUp()
    {
        float valley = Detail.Floor(new Xna(-10, 2));
        foreach (int room in new[] { 37, 39, 41, 43 })
        {
            int f = FaceOf(room);
            var c = Centre(f);
            float pass = Ground(f);
            float ridge = Detail.Height(new Xna(c.X - 190f, c.Y));      // the peaks beyond, to the west
            float share = (pass - valley) / (ridge - valley);
            Assert.True(share is > 0.3f and < 0.75f, $"pass room {room} at {pass:0.0}: {share:0.00} of the way from the valley ({valley:0.0}) to the ridge ({ridge:0.0})");
        }
        Assert.True(Detail.Height(new Xna(-660, -100)) > Snowline() - 15f, "the ridge west of the pass is high");
    }

    private static float Snowline() => TerrainDetail.Snowline;

    [Fact]
    public void TheSlopes_FillTheGap_ReachedFromTheValley_ButACliffStandsBelowThePass()
    {
        int western = FaceNamed("Western Slopes"), upper = FaceNamed("Upper Slopes"), lower = FaceNamed("Lower Slopes");
        Assert.True(Walk(new Num(-120, 40), Centre(western)), "up from room 2 onto the slopes");
        Assert.True(Walk(Centre(western), Centre(lower)) && Walk(Centre(western), Centre(upper)), "along the slopes");
        Assert.False(Walk(Centre(western), Centre(FaceOf(38))), "no way up the cliff to the pass");
        Assert.False(Walk(Centre(upper), Centre(FaceOf(11))), "no way up the cliff to Hydea");
        // The cliff: the pass stands well above the slopes right below it.
        float pass = TerrainHeights.GetHeight(Heights, Mesh, FaceOf(38), -400f, -10f);
        float below = TerrainHeights.GetHeight(Heights, Mesh, Mesh.FindFaceIndex(new Num(-375, -10)), -375f, -10f);
        Assert.True(pass - below > 10f, $"pass {pass:0.0} over the slope {below:0.0}");
        // The slopes rise from the valley toward the cliff.
        Assert.True(Ground(western) > Detail.Floor(new Xna(-120, 40)) + 8f);
    }

    [Fact]
    public void Selvra_OffTheBend_AndKharvel_OnALedgeOffThePass()
    {
        int selvra = FaceOf(99), kharvel = FaceOf(101);
        Assert.True(Walk(Centre(FaceOf(4)), Centre(selvra)), "Selvra from the bend");
        Assert.True(Walk(Centre(kharvel), Centre(FaceOf(40))), "Kharvel onto the pass");
        Assert.False(Walk(Centre(FaceNamed("Lower Slopes")), Centre(kharvel)), "Kharvel is not reached from the slopes");
        Assert.True(Mesh.Faces[selvra].Terrain == "city" && Mesh.Faces[kharvel].Terrain == "city");
        Assert.True(MathF.Abs(Ground(kharvel) - Room(40)) < 4f, "Kharvel at the pass's height");
    }

    [Fact]
    public void TheCaves_LieUnderTheMountain()
    {
        foreach (int room in new[] { 15, 17, 19, 66 })
        {
            int f = FaceOf(room);
            Assert.True(Detail.IsUnderground(f));
            var c = Centre(f);
            Assert.True(Detail.Height(new Xna(c.X, c.Y)) > Ground(f) + 10f, $"mountain over cave room {room}");
        }
        // The cave mouth goes down from the mines into the mountain.
        Assert.True(Room(13) > Room(15) + 10f);
    }

    [Fact]
    public void Xarra_LiesLower_BeyondTheRidge()
    {
        Assert.True(Room(56) < Room(39) - 20f, "Xarra below the pass");
        Assert.True(Detail.Height(new Xna(-700, -500)) > Room(39) + 20f, "the ridge between");
    }
}
