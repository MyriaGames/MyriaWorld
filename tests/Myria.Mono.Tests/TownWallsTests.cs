using System.Numerics;
using Myria.Mono.Lib.Navigation;
using Myria.Mono.Lib.Simulation;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>Town walls (world.json "walls"): solid everywhere except at the gates, for players
/// (Movement, so the realm and the client's prediction alike) and for monsters.</summary>
public class TownWallsTests
{
    private static readonly NavMesh Mesh = WorldData.LoadNavMesh();
    private static Wall Royas => Mesh.Walls.Walls.Single(w => w.Name == "Royas");

    // A square wall 0..20 with one 6-wide gate in the middle of its bottom edge (z = 0).
    private static readonly WallSet Square = new([new Wall("t",
        [new(0, 0), new(20, 0), new(20, 20), new(0, 20)], [(0, 0.5f, 6f, "gate")], thickness: 1f, towerSize: 2f)]);

    [Fact]
    public void Wall_SplitsAtTheGate_AndPutsTowersOnCornersAndBesideTheGate()
    {
        var w = Square.Walls[0];
        Assert.Contains(w.Segments, s => s.A == new Vector2(0, 0) && s.B == new Vector2(7, 0));
        Assert.Contains(w.Segments, s => s.A == new Vector2(13, 0) && s.B == new Vector2(20, 0));
        Assert.Equal(5, w.Segments.Count);                                  // 2 on the gate edge + 3 solid edges
        var gate = Assert.Single(w.Gates);
        Assert.Equal(new Vector2(10, 0), gate.Center);
        Assert.Equal(6f, gate.Width);
        Assert.Equal(4 + 2, w.Towers.Count);
        Assert.Contains(new Vector2(6, 0), w.Towers);                      // beside the opening, on the wall
        Assert.Contains(new Vector2(14, 0), w.Towers);
    }

    [Fact]
    public void Steps_ThroughTheWall_AreBlocked_ThroughTheGate_Allowed()
    {
        Assert.True(Square.Blocks(new(4, -1.5f), new(4, 1.5f)));           // straight through the wall
        Assert.True(Square.Blocks(new(4, -2f), new(4, -0.8f)));            // into its body (0.5 + 0.5 reach)
        Assert.False(Square.Blocks(new(10, -2f), new(10, 2f)));            // through the gate
        Assert.False(Square.Blocks(new(8, -1f), new(8, 1f)));              // anywhere in the free part of it
        Assert.True(Square.Blocks(new(6, -3f), new(6, -1.3f)));            // into a gate tower (1 + 0.5 reach)
        Assert.False(Square.Blocks(new(4, -0.8f), new(4, -1.2f)));         // already too close: may step away
    }

    [Fact]
    public void Movement_RefusesToWalkThroughAWall()
    {
        var w = new Wall("t", [new(0, 0), new(20, 0), new(20, 20), new(0, 20)], [], thickness: 1f, towerSize: 2f);
        var mesh = new NavMesh([new(-10, -10), new(30, -10), new(30, 30), new(-10, 30)],
                               [new NavFace { VertexIndices = [0, 1, 2, 3] }], walls: new WallSet([w]));
        var start = new Vector2(10, -1.1f);
        var step = Movement.Step(mesh, _ => null, (_, _) => true, null!, start, 0, new Vector2(0, 1), 0.1f);
        Assert.False(step.Moved);
        Assert.Equal(start, step.Position);
        Assert.True(Movement.Step(mesh, _ => null, (_, _) => true, null!, start, 0, new Vector2(0, -1), 0.1f).Moved);
    }

    [Fact]
    public void Royas_HasAWall_WithAGateNorthAndSouth()
    {
        Assert.Equal(2, Royas.Gates.Count);
        Assert.Contains(Royas.Gates, g => g.Name.Contains("North"));
        Assert.Contains(Royas.Gates, g => g.Name.Contains("South"));
        var center = new Vector2(-11, -16);
        var north = Royas.Gates.Single(g => g.Name.Contains("North")).Center;
        var south = Royas.Gates.Single(g => g.Name.Contains("South")).Center;
        Assert.True(north.Y > center.Y && south.Y < center.Y);
    }

    /// <summary>Walks from <paramref name="from"/> straight to <paramref name="to"/> with the real
    /// movement rule; true if it arrives.</summary>
    private static bool Walk(Vector2 from, Vector2 to)
    {
        var pos = from;
        int face = Mesh.FindFaceIndex(pos);
        Assert.True(face >= 0, $"start {from} is off the map");
        for (int i = 0; i < 2000 && Vector2.Distance(pos, to) > 0.5f; i++)
        {
            var step = Movement.Step(Mesh, _ => null, (_, _) => true, null!, pos, face, Vector2.Normalize(to - pos), 0.05f);
            if (!step.Moved) return false;
            (pos, face) = (step.Position, step.Face);
        }
        return Vector2.Distance(pos, to) <= 0.5f;
    }

    [Theory]
    [InlineData("North")]
    [InlineData("South")]
    public void Royas_IsEnteredThroughItsGates_NotOverTheWall(string which)
    {
        var gate = Royas.Gates.Single(g => g.Name.Contains(which));
        var inward = Vector2.Normalize(new Vector2(-11, -16) - gate.Center);
        var outside = gate.Center - inward * 8f;
        var inside  = gate.Center + inward * 8f;
        Assert.True(Walk(outside, inside), $"through the {which} gate");
        Assert.True(Walk(inside, outside), $"out of the {which} gate");

        // The same walk 20 units along the wall hits the wall.
        var off = gate.Along * 20f;
        Assert.False(Walk(outside + off, inside + off), $"over the {which} wall");
    }

    [Fact]
    public void NothingInRoyas_StandsInsideTheWall()
    {
        foreach (var f in Mesh.Faces)
        {
            foreach (var n in f.NpcPlacements)
                Assert.False(Mesh.Walls.IsInside(new(n.X, n.Z)), $"NPC {n.Id}");
            foreach (var g in f.GatherNodes)
                Assert.False(Mesh.Walls.IsInside(new(g.X, g.Z)), $"gather node {g.Label}");
        }
        // The shrine at the city centre (respawns and waypoint arrivals land beside it).
        var roy = Mesh.Faces.Select((f, i) => (f, i)).Single(x => x.f.RoomId == 1);
        var c = roy.f.VertexIndices.Aggregate(Vector2.Zero, (s, v) => s + Mesh.Vertices[v]) / roy.f.VertexIndices.Length;
        Assert.True(Mesh.Walls.DistanceTo(c) > 10f);
    }

    [Fact]
    public void AMonster_CannotChaseThroughTheWall()
    {
        // Royas' own faces have no monsters; check the rule SimMonster uses on the real wall.
        var wallPoint = Royas.Segments.OrderByDescending(s => Vector2.Distance(s.A, s.B)).First();
        var mid = (wallPoint.A + wallPoint.B) / 2f;
        var across = Vector2.Normalize(new Vector2(-(wallPoint.B - wallPoint.A).Y, (wallPoint.B - wallPoint.A).X));
        Assert.True(Mesh.Walls.Blocks(mid - across * 2f, mid + across * 2f));
    }
}
