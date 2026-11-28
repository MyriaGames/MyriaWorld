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
}
