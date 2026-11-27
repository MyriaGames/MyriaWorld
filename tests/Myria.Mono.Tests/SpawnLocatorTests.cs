using System.Numerics;
using Myria.Mono.Lib.Navigation;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// Where the player appears on entering the world and after death. Before this, both were
/// always the world origin: the saved room was written but never read back, and respawn
/// ignored discovered waypoints.
/// </summary>
public class SpawnLocatorTests
{
    // Three 10x10 squares side by side along X:
    //   face 0: x 0..10  (no room)   face 1: x 10..20 (room 1)   face 2: x 20..30 (room 2, locked in tests)
    private static readonly NavMesh Mesh = new(
        [
            new(0, 0), new(10, 0), new(20, 0), new(30, 0),
            new(0, 10), new(10, 10), new(20, 10), new(30, 10),
        ],
        [
            new NavFace { VertexIndices = [0, 1, 5, 4] },
            new NavFace { VertexIndices = [1, 2, 6, 5], RoomId = 1 },
            new NavFace { VertexIndices = [2, 3, 7, 6], RoomId = 2 },
        ]);

    private static bool AllOpen(int? _) => true;
    private static bool Room2Locked(int? room) => room != 2;

    [Fact]
    public void Start_UsesSavedPositionWhenOnMeshAndAccessible()
        => Assert.Equal(new Vector2(15, 5), SpawnLocator.ResolveStart(Mesh, new Vector2(15, 5), roomId: 1, AllOpen));

    [Fact]
    public void Start_OffMeshSavedPosition_FallsBackToSavedRoom()
    {
        var p = SpawnLocator.ResolveStart(Mesh, new Vector2(500, 500), roomId: 1, AllOpen);
        Assert.Equal(1, Mesh.FindFaceIndex(p));
    }

    [Fact]
    public void Start_NoSavedPosition_UsesSavedRoom()
    {
        var p = SpawnLocator.ResolveStart(Mesh, null, roomId: 2, AllOpen);
        Assert.Equal(2, Mesh.FindFaceIndex(p));
    }

    [Fact]
    public void Start_InaccessibleRoom_FallsBackToOrigin()
    {
        // e.g. the saved spot is in a room whose requirements the character no longer meets
        Assert.Equal(SpawnLocator.Origin, SpawnLocator.ResolveStart(Mesh, new Vector2(25, 5), roomId: 2, Room2Locked));
    }

    [Fact]
    public void Start_NothingSaved_IsOrigin()
        => Assert.Equal(SpawnLocator.Origin, SpawnLocator.ResolveStart(Mesh, null, null, AllOpen));

    [Fact]
    public void Start_UnknownRoom_IsOrigin()
        => Assert.Equal(SpawnLocator.Origin, SpawnLocator.ResolveStart(Mesh, null, roomId: 99, AllOpen));

    [Fact]
    public void Start_NonFiniteSavedPosition_IsIgnored()
        => Assert.Equal(1, Mesh.FindFaceIndex(
            SpawnLocator.ResolveStart(Mesh, new Vector2(float.NaN, 5), roomId: 1, AllOpen)));

    [Fact]
    public void Respawn_PicksTheNearestDiscoveredWaypoint()
    {
        var waypoints = new[] { new Vector2(5, 5), new Vector2(15, 5) };
        var p = SpawnLocator.ResolveRespawn(Mesh, deathPosition: new Vector2(19, 5), waypoints, AllOpen);
        Assert.Equal(1, Mesh.FindFaceIndex(p));
        Assert.True(Vector2.Distance(p, new Vector2(15, 5)) <= 2.2f + 0.001f); // stands next to the pillar
    }

    [Fact]
    public void Respawn_SkipsWaypointsInLockedRooms()
    {
        var waypoints = new[] { new Vector2(25, 5), new Vector2(5, 5) };
        var p = SpawnLocator.ResolveRespawn(Mesh, deathPosition: new Vector2(26, 5), waypoints, Room2Locked);
        Assert.Equal(0, Mesh.FindFaceIndex(p));
    }

    [Fact]
    public void Respawn_NoWaypoints_IsOrigin()
        => Assert.Equal(SpawnLocator.Origin, SpawnLocator.ResolveRespawn(Mesh, new Vector2(15, 5), [], AllOpen));

    [Fact]
    public void PointInFace_LiesInsideThatFace()
    {
        for (int fi = 0; fi < Mesh.Faces.Length; fi++)
            Assert.Equal(fi, Mesh.FindFaceIndex(SpawnLocator.PointInFace(Mesh, fi)!.Value));
    }
}
