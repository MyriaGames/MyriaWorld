using Myria.Lib.Core.Services;
using Myria.Mono.Lib.Navigation;
using Myria.Mono.Lib.Simulation;
using Myria.Mono.World;
using Xunit;
using Num = System.Numerics.Vector2;
using Xna = Microsoft.Xna.Framework.Vector2;

namespace Myria.Mono.Tests;

/// <summary>Royas (Hāiyōfu) and its valley (Borogirotsu), as Myria.Story describes them: the stream
/// runs north to south through the village and is crossed there only at the footbridge; the trail
/// from Hydea comes down the western mountains, in from the west, and carries on south along the
/// stream's west bank to Gerlyas and the lake; no wall; mountains round the valley, higher in the
/// west; the floor falls toward the lake.</summary>
[Collection("GameData")]
public class RoyasValleyTests
{
    private static readonly NavMesh Mesh = WorldData.LoadNavMesh();
    private static Brook Stream => Mesh.Brooks.Single(b => b.Name == "Shogobōmōfu");
    private static Bridge Footbridge => Stream.Bridges.Single();
    private static Valley Valley => Mesh.Valleys.Single(v => v.Name == "Borogirotsu");
    private static Lake Lake => Mesh.Lakes.Single(l => l.Name == "Ninosubirofu");
    private static readonly float[] Heights = TerrainHeights.Build(Mesh);
    private static TerrainDetail Detail => TerrainDetail.For(Heights)!;

    private static bool Walk(Num from, Num to)
    {
        var pos = from;
        int face = Mesh.FindFaceIndex(pos);
        Assert.True(face >= 0, $"start {from} is off the map");
        for (int i = 0; i < 6000 && Num.Distance(pos, to) > 0.5f; i++)
        {
            var step = Movement.Step(Mesh, _ => null, (_, _) => true, null!, pos, face, Num.Normalize(to - pos), 0.05f);
            if (!step.Moved) return false;
            (pos, face) = (step.Position, step.Face);
        }
        return Num.Distance(pos, to) <= 0.5f;
    }

    private static bool WalkAlong(IReadOnlyList<Num> points)
    {
        for (int i = 0; i + 1 < points.Count; i++)
            if (!Walk(points[i], points[i + 1])) return false;
        return true;
    }

    [Fact]
    public void InTheVillage_TheStreamIsCrossedAtTheFootbridgeOnly_DownTheValleyItCanBeWaded()
    {
        Assert.True(Walk(new(0, 2), new(20, 2)), "over the footbridge");
        Assert.True(Walk(new(20, 2), new(0, 2)), "back");
        foreach (float z in new[] { 30f, 15f, -12f, -40f, -65f })
            Assert.False(Walk(new(0, z), new(24, z)), $"waded across in the village at z {z}");
        Assert.True(Walk(new(-10, -230), new(50, -230)), "waded across below the village");
        Assert.DoesNotContain(Mesh.Walls.Walls, w => w.Name == "Royas");
    }

    [Fact]
    public void OnTheFootbridge_OneWalksOnItsDeck_NotInTheStreamBelow()
    {
        var at = Footbridge.At;
        int face = Mesh.FindFaceIndex(at);
        Assert.Equal("bridge", Mesh.Faces[face].Terrain);
        float walk = TerrainHeights.GetHeight(Heights, Mesh, face, at.X, at.Y);
        Assert.Equal(Detail.Deck(Footbridge), walk, 3);
        Assert.True(walk - Detail.Floor(at) > 0.8f, "the deck stands over the bed");
    }

    [Fact]
    public void InTheVillage_TheWaterRunsLevelWithTheFloor_NotUpTowardTheMountains()
    {
        // The stream's centre line in the village lies in the gap between the banks (no face).
        foreach (float z in new[] { 40f, 30f, 15f, -12f, -40f, -65f })
        {
            var c = new Xna(Stream.Points.Count > 0 ? StreamX(z) : 12f, z);
            float bank = MathF.Min(Detail.Height(c + new Xna(Stream.Width / 2f + 1f, 0)), Detail.Height(c - new Xna(Stream.Width / 2f + 1f, 0)));
            Assert.True(MathF.Abs(Detail.Height(c) - (bank - 1.1f)) < 0.6f, $"stream at z {z}: {Detail.Height(c)} vs banks {bank}");
        }
    }

    private static float StreamX(float z)
    {
        var pts = Stream.Points;
        for (int i = 0; i + 1 < pts.Count; i++)
            if ((pts[i].Y - z) * (pts[i + 1].Y - z) <= 0f)
                return pts[i].X + (pts[i + 1].X - pts[i].X) * (z - pts[i].Y) / (pts[i + 1].Y - pts[i].Y);
        return pts[0].X;
    }

    [Fact]
    public void Royas_HasOneWaypointShrine()
    {
        var (_, waypoints) = WorldDecorationSpawner.Build(Mesh, Heights);
        Assert.Single(waypoints, w => w.RoomId == RoyasValley.RoomId);
        Assert.Equal(waypoints.Count, waypoints.Select(w => w.RoomId).Distinct().Count());
    }

    [Fact]
    public void Royas_NpcsSpawnOnce_ThoughTheVillageHasManyFaces()
    {
        Myria.Mono.Services.WorldDataService.EnsureLoaded(online: false);
        var (buildings, _) = WorldDecorationSpawner.Build(Mesh, Heights);
        var npcs = WorldNpc.SpawnAll(Mesh, buildings, Heights);
        Assert.NotEmpty(npcs);
        Assert.All(npcs.GroupBy(n => (n.Position.X, n.Position.Z)), g => Assert.Single(g));
    }

    [Fact]
    public void TheTrail_ComesDownFromTheWest_ThroughTheVillage_AndOnSouthToTheLake()
    {
        var tsawmah = Valley.Trails.Single(t => t.Name == "Tsawmāh").Points;
        var shonimofu = Valley.Trails.Single(t => t.Name == "Shonimōfu").Points;
        Assert.True(WalkAlong(tsawmah.Skip(1).ToList()), "down the Tsawmāh");
        Assert.True(WalkAlong([tsawmah[^1], new(-36, 2), new(-10, 2), new(-10, -30), shonimofu[0]]), "through the village");
        Assert.True(WalkAlong(shonimofu), "down the Shonimōfu to the lake");

        // In from the west, not from the north: the village's west edge leads to the trail's room,
        // and north of the village there is no ground (mountains close the valley).
        Assert.Equal(2, Mesh.FaceAt(tsawmah[^1] - new Num(6, 0))?.RoomId);
        Assert.Equal(-1, Mesh.FindFaceIndex(new Num(0, 70)));
        // South of the village it stays on the stream's west bank.
        foreach (var p in shonimofu.Skip(1).SkipLast(1))
        {
            float streamX = Stream.Points.Zip(Stream.Points.Skip(1)).Where(s => (s.First.Y - p.Y) * (s.Second.Y - p.Y) <= 0)
                .Select(s => s.First.X + (p.Y - s.First.Y) / (s.Second.Y - s.First.Y) * (s.Second.X - s.First.X)).First();
            Assert.True(p.X < streamX - 15f, $"trail at {p} is not west of the stream");
        }
    }

    [Fact]
    public void TheVillage_IsRoomOne_ConvexFaces_AllReachableFromTheShrineYard()
    {
        var village = Enumerable.Range(0, Mesh.Faces.Length).Where(f => Mesh.Faces[f].RoomId == 1).ToList();
        Assert.True(village.Count > 10);
        Assert.Equal(0, village[0]);
        Assert.Equal("city", Mesh.Faces[0].Terrain);
        foreach (int f in village) Assert.True(Convex(f), $"face {f} is not convex");
        var seen = new HashSet<int> { 0 };
        var queue = new Queue<int>([0]);
        while (queue.Count > 0)
            foreach (var (next, _, _) in Mesh.Faces[queue.Dequeue()].Portals)
                if (village.Contains(next) && seen.Add(next)) queue.Enqueue(next);
        Assert.Equal(village.Count, seen.Count);
        Assert.Contains(village, f => Mesh.Faces[f].Terrain == "bridge");
        Assert.True(Mesh.FindFaceIndex(SpawnLocator.Origin) >= 0, "new characters start on the ground");
        Assert.True(Stream.DistanceTo(SpawnLocator.Origin) > Stream.Width / 2f);
    }

    [Fact]
    public void TheNpcs_StandOnTheirBank_ByThePath_AndCanBeTalkedTo()
    {
        var reach = new NpcReach(Mesh, RoomService.GetRoomById);
        var npcs = RoyasValley.Buildings(Mesh).Where(b => b.NpcId != "").ToList();
        Assert.Equal(RoomService.GetRoomById(1)!.NpcRefs.Select(n => n.Id).OrderBy(x => x), npcs.Select(b => b.NpcId).OrderBy(x => x));
        foreach (var b in npcs)
        {
            var spot = new Num(b.CenterX, b.CenterZ);
            int f = Mesh.FindFaceIndex(spot);
            Assert.True(f >= 0 && Mesh.Faces[f].RoomId == 1, $"{b.NpcId} stands off the village");
            Assert.True(reach.IsNear(b.NpcId, spot), $"{b.NpcId} can't be talked to where it stands");
            Assert.True(PathDistance(spot) < 6f, $"{b.NpcId} stands {PathDistance(spot):0.0} from the path");
            bool east = spot.X > Footbridge.At.X;
            Assert.Equal(b.NpcId == "villager_ceralith", east);
        }
    }

    [Fact]
    public void TheBuildings_StandOnTheirPlots_ClearOfTheWater_AndThePaths()
    {
        foreach (var b in RoyasValley.Buildings(Mesh))
        {
            var house = b.House!.Value;
            var p = new Num(house.X, house.Y);
            Assert.True(Mesh.FaceAt(p)?.RoomId == 1, $"{b.Name} stands outside the village");
            Assert.True(Stream.DistanceTo(p) > Stream.Width / 2f + 7f, $"{b.Name} stands in the stream");
            Assert.True(PathDistance(p) > 6.5f, $"{b.Name} stands on the path");
            for (int k = 0; k < 8; k++)
                Assert.True(Mesh.FindFaceIndex(p + new Num(MathF.Cos(k * 0.785f), MathF.Sin(k * 0.785f)) * 5.5f) >= 0, $"{b.Name} hangs over the edge");
        }
        foreach (var (c, half) in RoyasValley.Fences(Mesh))
            foreach (var corner in new[] { c + half, c - half, c + new Xna(half.X, -half.Y), c - new Xna(half.X, -half.Y) })
            {
                var p = new Num(corner.X, corner.Y);
                Assert.True(Mesh.FaceAt(p)?.RoomId == 1 && Stream.DistanceTo(p) > 4f && PathDistance(p) > 2f, $"fence at {c}");
            }
    }

    [Fact]
    public void TheFloor_IsLowByTheStream_FallsTowardTheLake_AndIsLevelOnThePlots()
    {
        var samples = new List<(Num P, float H, float D)>();
        for (int f = 0; f < Mesh.Faces.Length; f++)
        {
            if (!Detail.Covers(f)) continue;
            var c = Centre(f);
            foreach (var o in new[] { Num.Zero, new Num(6, 0), new Num(-6, 0), new Num(0, 6), new Num(0, -6) })
                if (Mesh.FindFaceIndex(c + o) == f)
                    samples.Add((c + o, TerrainHeights.GetHeight(Heights, Mesh, f, c.X + o.X, c.Y + o.Y), Stream.DistanceTo(c + o)));
        }
        float near = samples.Where(s => s.D < 10f && s.P.Y > -200).Average(s => s.H);
        float far = samples.Where(s => s.D > 35f && s.P.Y > -200).Average(s => s.H);
        Assert.True(far - near > 2f, $"valley sides {far:0.0} vs stream {near:0.0}");
        float north = samples.Where(s => s.P.Y > -100).Average(s => s.H);
        float south = samples.Where(s => s.P.Y < -600).Average(s => s.H);
        Assert.True(north - south > 3f, $"north {north:0.0}, south {south:0.0}");

        foreach (var (c, _) in RoyasValley.Plots(Mesh))
        {
            var hs = Enumerable.Range(0, 12).Select(k => Detail.Floor(c + new Xna(MathF.Cos(k * 0.52f), MathF.Sin(k * 0.52f)) * 4f)).ToList();
            Assert.True(hs.Max() - hs.Min() < 0.35f, $"plot at {c} slopes {hs.Max() - hs.Min():0.00}");
        }
    }

    [Fact]
    public void TheStream_CanBeWaded_KneeDeep_WhereThereIsGround()
    {
        var at = new Xna(20, -200);   // on the stream's line, below the village
        float bank = MathF.Min(Detail.Floor(at + new Xna(Stream.Width / 2f, 0)), Detail.Floor(at - new Xna(Stream.Width / 2f, 0)));
        float bed = Detail.Floor(at);
        Assert.InRange(bank - bed, 0.6f, 1.6f);
    }

    [Fact]
    public void WhereGroundMeetsGround_ThereIsNoStep()
    {
        // Valley edges against other ground, and every other edge between two faces: both sides agree.
        int checkedEdges = 0, valleyEdges = 0;
        for (int f = 0; f < Mesh.Faces.Length; f++)
        {
            if (!Detail.Covers(f) || Detail.IsUnderground(f)) continue;
            foreach (var (other, va, vb) in Mesh.Faces[f].Portals)
            {
                if (other < f || !Detail.Covers(other) || Detail.IsUnderground(other)) continue;
                if (Mesh.Faces[f].Level is { } la && Mesh.Faces[other].Level is { } lb && la != lb) continue;   // terraces: a retaining wall between
                foreach (float t in new[] { 0.25f, 0.5f, 0.75f })
                {
                    var p = Num.Lerp(Mesh.Vertices[va], Mesh.Vertices[vb], t);
                    if (Mesh.Faces[f].Terrain == "bridge" || Mesh.Faces[other].Terrain == "bridge") continue;
                    float inside = TerrainHeights.GetHeight(Heights, Mesh, f, p.X, p.Y);
                    float outside = TerrainHeights.GetHeight(Heights, Mesh, other, p.X, p.Y);
                    Assert.True(MathF.Abs(inside - outside) < 0.05f, $"faces {f}/{other} at {p}: {inside:0.00} vs {outside:0.00}");
                }
                checkedEdges++;
                if (Detail.IsValley(f) != Detail.IsValley(other)) valleyEdges++;
            }
        }
        Assert.True(checkedEdges > 100 && valleyEdges >= 5, $"{checkedEdges} edges, {valleyEdges} at the valley");
    }

    [Fact]
    public void Mountains_CloseTheValley_AndTheLakeLiesBelowItsShore()
    {
        Assert.NotNull(Detail.Mountains);
        float east = Detail.Height(new Xna(110, -20));     // the Hōfubōi, east of the village
        float north = Detail.Height(new Xna(-10, 110));    // where the valley closes, north of the village
        float floor = Detail.Floor(new Xna(-10, 2));
        Assert.True(east - floor > 8f && north - floor > 12f, $"east {east:0.0}, north {north:0.0}, floor {floor:0.0}");

        // The lake: no ground over it, its bed under its surface, its shore (a new area) above it.
        var middle = Lake.Ring.Aggregate(Num.Zero, (s, p) => s + p) / Lake.Ring.Count;
        Assert.Equal(-1, Mesh.FindFaceIndex(middle));
        Assert.True(Detail.Height(middle) < Lake.Level - 1f);
        var shore = Mesh.Faces.Single(f => f.RoomName.Trim() == "Ninosubirofu");
        Assert.True(Valley.Contains(shore));
        var shoreCentre = shore.VertexIndices.Aggregate(Num.Zero, (s, v) => s + Mesh.Vertices[v]) / shore.VertexIndices.Length;
        Assert.True(Detail.Floor(shoreCentre) > Lake.Level + 0.3f);
        Assert.True(Walk(new Num(-11, -722), shoreCentre), "from Gerlyas down to the shore");

        // The trail comes down: its room by the mountains stands well above the village.
        var room3 = Enumerable.Range(0, Mesh.Faces.Length).Single(f => Mesh.Faces[f].RoomId == 3);
        Assert.True(Detail.Floor(new Xna(Centre(room3).X, Centre(room3).Y)) - floor > 8f);
    }
    private static float PathDistance(Num p)
    {
        float best = Valley.Trails.Min(t => t.DistanceTo(p));
        for (int f = 0; f < Mesh.Faces.Length; f++)
        {
            if (Mesh.Faces[f].RoomId != 1 || Mesh.Faces[f].Terrain is not ("dirt" or "city" or "bridge")) continue;
            if (Mesh.FindFaceIndex(p) == f) return 0f;
            var idx = Mesh.Faces[f].VertexIndices;
            for (int i = 0; i < idx.Length; i++)
                best = MathF.Min(best, WallSet.DistanceToSegment(p, Mesh.Vertices[idx[i]], Mesh.Vertices[idx[(i + 1) % idx.Length]]));
        }
        return best;
    }

    private static Num Centre(int f)
    {
        var idx = Mesh.Faces[f].VertexIndices;
        return idx.Aggregate(Num.Zero, (s, v) => s + Mesh.Vertices[v]) / idx.Length;
    }

    private static bool Convex(int f)
    {
        var idx = Mesh.Faces[f].VertexIndices;
        int sign = 0;
        for (int i = 0; i < idx.Length; i++)
        {
            Num a = Mesh.Vertices[idx[i]], b = Mesh.Vertices[idx[(i + 1) % idx.Length]], c = Mesh.Vertices[idx[(i + 2) % idx.Length]];
            float cross = (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);
            if (MathF.Abs(cross) < 0.05f) continue;
            int s = MathF.Sign(cross);
            if (sign != 0 && s != sign) return false;
            sign = s;
        }
        return true;
    }
}
