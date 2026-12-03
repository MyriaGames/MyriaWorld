using Myria.Lib.Core.Services;
using Myria.Mono.Lib.Navigation;
using Myria.Mono.Lib.Simulation;
using Myria.Mono.World;
using Xunit;
using Num = System.Numerics.Vector2;
using Xna = Microsoft.Xna.Framework.Vector2;

namespace Myria.Mono.Tests;

/// <summary>Royas as a mountain-valley village: a brook through it that only the bridge crosses, a
/// path from gate to gate with the buildings and NPCs along it (half before the bridge, half after),
/// and uneven valley ground that meets the roads outside without a step.</summary>
[Collection("GameData")]
public class RoyasValleyTests
{
    private static readonly NavMesh Mesh = WorldData.LoadNavMesh();
    private static Wall Royas => Mesh.Walls.Walls.Single(w => w.Name == "Royas");
    private static Brook Brook => Mesh.Brooks.Single(b => b.Name == "Royas Brook");
    private static Bridge Bridge => Brook.Bridges.Single();
    private static Num Across => new(Bridge.Along.Y, -Bridge.Along.X);

    private static bool Walk(Num from, Num to)
    {
        var pos = from;
        int face = Mesh.FindFaceIndex(pos);
        Assert.True(face >= 0, $"start {from} is off the map");
        for (int i = 0; i < 4000 && Num.Distance(pos, to) > 0.5f; i++)
        {
            var step = Movement.Step(Mesh, _ => null, (_, _) => true, null!, pos, face, Num.Normalize(to - pos), 0.05f);
            if (!step.Moved) return false;
            (pos, face) = (step.Position, step.Face);
        }
        return Num.Distance(pos, to) <= 0.5f;
    }

    [Fact]
    public void TheBrook_IsCrossedAtTheBridge_AndNowhereElse()
    {
        var south = Bridge.At - Bridge.Along * 8f;
        var north = Bridge.At + Bridge.Along * 8f;
        Assert.True(Walk(south, north), "over the bridge");
        Assert.True(Walk(north, south), "back over the bridge");
        foreach (float u in new[] { -30f, -15f, 15f, 30f })
        {
            var at = Bridge.At + Across * u;
            Assert.False(Walk(at - Bridge.Along * 9f, at + Bridge.Along * 9f), $"waded across {u} from the bridge");
        }
    }

    [Fact]
    public void ThePath_RunsFromGateToGate_OverTheBridge()
    {
        var south = Royas.Gates.Single(g => g.Name.Contains("South")).Center;
        var north = Royas.Gates.Single(g => g.Name.Contains("North")).Center;
        var inward = Num.Normalize(north - south);
        Assert.True(Walk(south + inward * 3f, north - inward * 3f));
        Assert.True(WallSet.DistanceToSegment(Bridge.At, south, north) < 0.5f, "the bridge is on the path");
    }

    [Fact]
    public void TheVillage_IsConvexFaces_AllReachableFromThePlaza_AndRoomOneIsThePlazaOnly()
    {
        var town = Enumerable.Range(0, Mesh.Faces.Length).Where(f => Royas.Encloses(Centre(f))).ToList();
        Assert.True(town.Count > 10);
        foreach (int f in town) Assert.True(Convex(f), $"face {f} is not convex");
        var seen = new HashSet<int> { 0 };
        var queue = new Queue<int>([0]);
        while (queue.Count > 0)
            foreach (var (next, _, _) in Mesh.Faces[queue.Dequeue()].Portals)
                if (town.Contains(next) && seen.Add(next)) queue.Enqueue(next);
        Assert.Equal(town.Count, seen.Count);
        Assert.Equal([0], Enumerable.Range(0, Mesh.Faces.Length).Where(f => Mesh.Faces[f].RoomId == 1));
        Assert.Equal("city", Mesh.Faces[0].Terrain);
        Assert.Contains(town, f => Mesh.Faces[f].Terrain == "bridge");
        Assert.Contains(town, f => Mesh.Faces[f].Terrain == "dirt");
    }

    [Fact]
    public void TheNpcs_StandAlongThePath_HalfBeforeTheBridge_AndCanBeTalkedTo()
    {
        var reach = new NpcReach(Mesh, RoomService.GetRoomById);
        var buildings = RoyasValley.Buildings(Mesh);
        var npcs = buildings.Where(b => b.NpcId != "").ToList();
        Assert.Equal(RoomService.GetRoomById(1)!.NpcRefs.Select(n => n.Id).OrderBy(x => x), npcs.Select(b => b.NpcId).OrderBy(x => x));

        int before = 0, after = 0;
        foreach (var b in npcs)
        {
            var spot = new Num(b.CenterX, b.CenterZ);
            Assert.True(Mesh.FindFaceIndex(spot) >= 0, $"{b.NpcId} stands off the ground");
            Assert.False(Mesh.Walls.IsInside(spot), $"{b.NpcId} stands in the wall");
            Assert.True(reach.IsNear(b.NpcId, spot), $"{b.NpcId} can't be talked to where it stands");
            if (Num.Dot(spot - Bridge.At, Bridge.Along) < 0) before++; else after++;
        }
        Assert.Equal(2, before);
        Assert.Equal(3, after);
    }

    [Fact]
    public void TheBuildings_StandOnTheirPlots_ClearOfTheWater_ThePath_AndTheWalls()
    {
        var south = Royas.Gates.Single(g => g.Name.Contains("South")).Center;
        var north = Royas.Gates.Single(g => g.Name.Contains("North")).Center;
        foreach (var b in RoyasValley.Buildings(Mesh))
        {
            var house = b.House!.Value;
            var p = new Num(house.X, house.Y);
            Assert.True(Royas.Encloses(p), $"{b.Name} is outside the town");
            Assert.True(Mesh.FindFaceIndex(p) >= 0, $"{b.Name} stands off the ground");
            Assert.True(Brook.DistanceTo(p) > Brook.Width / 2f + 4f, $"{b.Name} stands in the brook");
            Assert.True(WallSet.DistanceToSegment(p, south, north) > 7f, $"{b.Name} stands on the path");
            Assert.True(Mesh.Walls.DistanceTo(p) > 7f, $"{b.Name} stands in the wall");
        }
    }

    [Fact]
    public void TheGround_IsUneven_LowByTheBrook_LevelOnPlots_AndMeetsTheRoadsWithoutAStep()
    {
        var heights = TerrainHeights.Build(Mesh);
        var detail = TerrainDetail.For(heights);
        Assert.NotNull(detail);
        Assert.True(detail!.Covers(0));

        // Uneven: heights over the town spread out, and the valley rises away from the brook.
        var samples = new List<(float H, float D)>();
        for (float x = -90; x <= 60; x += 3)
            for (float z = -90; z <= 55; z += 3)
            {
                var p = new Num(x, z);
                int f = Mesh.FindFaceIndex(p);
                if (f < 0 || !detail.Covers(f)) continue;
                samples.Add((TerrainHeights.GetHeight(heights, Mesh, f, x, z), Brook.DistanceTo(p)));
            }
        float near = samples.Where(s => s.D < 8f).Average(s => s.H);
        float far = samples.Where(s => s.D > 35f).Average(s => s.H);
        Assert.True(far - near > 2f, $"valley sides {far:0.0} vs brook {near:0.0}");
        float mean = samples.Average(s => s.H);
        Assert.True(MathF.Sqrt(samples.Average(s => (s.H - mean) * (s.H - mean))) > 0.8f, "too flat");

        // Level where the buildings stand.
        foreach (var (c, _) in RoyasValley.Plots(Mesh))
        {
            var hs = Enumerable.Range(0, 12).Select(k => detail.Height(c + new Xna(MathF.Cos(k * 0.52f), MathF.Sin(k * 0.52f)) * 4f)).ToList();
            Assert.True(hs.Max() - hs.Min() < 0.35f, $"plot at {c} slopes {hs.Max() - hs.Min():0.00}");
        }

        // At the gates the town's ground equals the road's (no step, no crack).
        foreach (var gate in Royas.Gates)
        {
            int road = Enumerable.Range(0, Mesh.Faces.Length).First(f => !detail.Covers(f) && OnEdgeOf(f, gate.Center));
            int town = Enumerable.Range(0, Mesh.Faces.Length).First(f => detail.Covers(f) && OnEdgeOf(f, gate.Center));
            float roadH = TerrainHeights.GetHeight(heights, Mesh, road, gate.Center.X, gate.Center.Y);
            float townH = TerrainHeights.GetHeight(heights, Mesh, town, gate.Center.X, gate.Center.Y);
            Assert.True(MathF.Abs(roadH - townH) < 0.05f, $"{gate.Name}: road {roadH:0.00}, town {townH:0.00}");
        }
    }

    private static Num Centre(int f)
    {
        var idx = Mesh.Faces[f].VertexIndices;
        return idx.Aggregate(Num.Zero, (s, v) => s + Mesh.Vertices[v]) / idx.Length;
    }

    private static bool OnEdgeOf(int f, Num p)
    {
        var idx = Mesh.Faces[f].VertexIndices;
        for (int i = 0; i < idx.Length; i++)
            if (WallSet.DistanceToSegment(p, Mesh.Vertices[idx[i]], Mesh.Vertices[idx[(i + 1) % idx.Length]]) < 0.01f) return true;
        return false;
    }

    private static bool Convex(int f)
    {
        var idx = Mesh.Faces[f].VertexIndices;
        int sign = 0;
        for (int i = 0; i < idx.Length; i++)
        {
            Num a = Mesh.Vertices[idx[i]], b = Mesh.Vertices[idx[(i + 1) % idx.Length]], c = Mesh.Vertices[idx[(i + 2) % idx.Length]];
            float cross = (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);
            if (MathF.Abs(cross) < 1e-4f) continue;
            int s = MathF.Sign(cross);
            if (sign != 0 && s != sign) return false;
            sign = s;
        }
        return true;
    }
}
