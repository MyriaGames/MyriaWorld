using Myria.Lib.Core.Services;
using Myria.Mono.Lib.Navigation;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// Mono's world (Content/world.json) ties every navmesh face to a room id, and since Mono ships
/// Myria.Lib.Core's rooms.json directly, a room removed or renumbered there would silently break
/// that face: no name, NPCs, monsters or access rules. This catches it at test time.
/// </summary>
[Collection("GameData")]
public class WorldRoomDataTests
{
    [Fact]
    public void EveryNavmeshRoomIdExistsInTheShippedRoomData()
    {
        var mesh = NavMeshLoader.Load(Path.Combine("Content", "world.json"));
        var faceRoomIds = mesh.Faces.Where(f => f.RoomId.HasValue).Select(f => f.RoomId!.Value).Distinct().ToList();
        Assert.NotEmpty(faceRoomIds);

        var missing = faceRoomIds.Where(id => RoomService.GetRoomById(id) == null).OrderBy(id => id).ToList();
        Assert.True(missing.Count == 0, $"navmesh faces reference unknown room ids: {string.Join(", ", missing)}");
    }

    [Fact]
    public void EveryNpcPlacedInMonosWorldResolves()
    {
        // WorldNpc.SpawnAll places room.NpcRefs; an NPC id in rooms.json without an npcs.json entry
        // would spawn a nameless NPC with no services.
        var mesh = NavMeshLoader.Load(Path.Combine("Content", "world.json"));
        var rooms = mesh.Faces.Where(f => f.RoomId.HasValue).Select(f => RoomService.GetRoomById(f.RoomId!.Value))
                        .Where(r => r != null).Distinct();
        foreach (var room in rooms)
            foreach (var npcId in room!.Npcs)
                Assert.True(NpcService.TryGet(npcId, out _), $"room {room.Id} lists unknown NPC '{npcId}'");
    }
}
