using System.Numerics;
using Myria.Lib.Core.Entities.Maps;
using Myria.Lib.Core.Entities.NPCs;
using Myria.Mono.Lib.Navigation;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>P4: the realm's "is this NPC here?" for non-combat actions.</summary>
public class NpcReachTests
{
    // Face 0: town (room 1, the smith lives here), x 0..100. Face 1: fields (room 2), x 100..200.
    private static readonly NavMesh Mesh = new(
        [new(0, 0), new(100, 0), new(200, 0), new(0, 100), new(100, 100), new(200, 100)],
        [
            new NavFace { VertexIndices = [0, 1, 4, 3], RoomId = 1 },
            new NavFace { VertexIndices = [1, 2, 5, 4], RoomId = 2 },
        ]);

    private static readonly Room Town = new("Town", "") { Id = 1, NpcRefs = [new Npc { Id = "smith" }] };

    private static NpcReach Reach() => new(Mesh, id => id == 1 ? Town : null);

    [Fact]
    public void InTheNpcsRoom_IsNear()
        => Assert.True(Reach().IsNear("smith", new Vector2(10, 50)));

    [Fact]
    public void JustOverTheBorder_IsNear_FartherOut_Isnt()
    {
        var reach = Reach();
        Assert.True(reach.IsNear("SMITH", new Vector2(100 + NpcReach.Reach - 1, 50)));   // ids ignore case
        Assert.False(reach.IsNear("smith", new Vector2(100 + NpcReach.Reach + 1, 50)));
    }

    [Fact]
    public void AnUnknownNpc_IsNeverNear()
        => Assert.False(Reach().IsNear("nobody", new Vector2(10, 50)));

    [Fact]
    public void InAWalledTown_TheNpcIsNear_FromEveryFaceInsideTheWalls()
    {
        // A town 0..200 split into its room's face (x 0..40) and a far face of no room (x 160..200),
        // with a gap between them (a brook); the wall runs round the whole town.
        var mesh = new NavMesh(
            [new(0, 0), new(40, 0), new(40, 100), new(0, 100), new(160, 0), new(200, 0), new(200, 100), new(160, 100)],
            [new NavFace { VertexIndices = [0, 1, 2, 3], RoomId = 1 }, new NavFace { VertexIndices = [4, 5, 6, 7] }],
            walls: new WallSet([new Wall("Town", [new(0, 0), new(200, 0), new(200, 100), new(0, 100)], [])]));
        var reach = new NpcReach(mesh, id => id == 1 ? Town : null);
        Assert.True(reach.IsNear("smith", new Vector2(190, 50)));       // across the brook, still in town
        Assert.False(Reach().IsNear("smith", new Vector2(190, 50)));    // no wall: only near the room's face
    }
}
