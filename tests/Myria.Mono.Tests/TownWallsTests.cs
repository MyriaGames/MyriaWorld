using System.Numerics;
using Myria.Mono.Lib.Navigation;
using Myria.Mono.Lib.Simulation;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>Town walls (world.json "walls"): solid everywhere except at the gates, for players
/// (Movement, so the realm and the client's prediction alike) and for monsters. No town has one at
/// the moment (Royas lost its own); the rules stay for walled towns to come.</summary>
public class TownWallsTests
{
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
    public void AMonster_CannotChaseThroughTheWall()
        => Assert.True(Square.Blocks(new(10, 18f), new(10, 22f)));   // the rule SimMonster uses

    [Fact]
    public void Royas_HasNoWall()
        => Assert.DoesNotContain(WorldData.LoadNavMesh().Walls.Walls, w => w.Name == "Royas");   // a ten-person village (Hāiyōfu.md)
}
