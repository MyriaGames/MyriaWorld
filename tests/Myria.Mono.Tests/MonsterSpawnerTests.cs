using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Maps;
using Myria.Lib.Core.Entities.Monsters;
using Myria.Mono.Lib.Spawning;
using Myria.Mono.Lib.Navigation;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// MonsterSpawner.Spawn is pure data logic (NavMesh/Room/Zone are plain data, no GraphicsDevice
/// involved), unlike most of Mono's world code — worth covering directly rather than only via
/// smoke-testing the running game, since "rooms should have a good amount of monsters" is
/// otherwise only checkable by eyeballing a live session.
/// </summary>
public class MonsterSpawnerTests
{
    // A single square face spanning (0,0)-(10,10) — plenty of room for the 4-6 unit spawn zones.
    private static NavMesh MakeSquareMesh()
    {
        var verts = new System.Numerics.Vector2[] { new(0, 0), new(10, 0), new(10, 10), new(0, 10) };
        var face  = new NavFace { VertexIndices = [0, 1, 2, 3], RoomId = 1 };
        return new NavMesh(verts, [face]);
    }

    private static Room MakeMonsterRoom()
    {
        var monster = new Monster(1, "Goblin", new Stats { Strength = 8 }, "", 5);
        return new Room("Test Room", "") { HasMonsters = true, Monsters = [monster] };
    }

    [Fact]
    public void SpawnsSeveralMonstersPerZone()
    {
        var mesh  = MakeSquareMesh();
        var room  = MakeMonsterRoom();
        var zones = new[] { new SpawnZone(new System.Numerics.Vector2(5, 5), 3f) };

        var spawned = MonsterSpawner.Spawn(mesh, 0, room, zones);

        Assert.InRange(spawned.Count, 3, 5); // MinPerZone..MaxPerZone for a single zone
    }

    [Fact]
    public void SpawnsMoreMonstersWithMoreZones()
    {
        var mesh  = MakeSquareMesh();
        var room  = MakeMonsterRoom();
        var zones = new[]
        {
            new SpawnZone(new System.Numerics.Vector2(3, 3), 2f),
            new SpawnZone(new System.Numerics.Vector2(7, 7), 2f),
        };

        var spawned = MonsterSpawner.Spawn(mesh, 0, room, zones);

        Assert.InRange(spawned.Count, 6, 10); // two zones, MinPerZone..MaxPerZone each
    }

    [Fact]
    public void FallsBackToFaceWideSpawnWhenNoZonesExist()
    {
        var mesh = MakeSquareMesh();
        var room = MakeMonsterRoom();

        var spawned = MonsterSpawner.Spawn(mesh, 0, room, []);

        Assert.InRange(spawned.Count, 3, 5); // same batch size as one zone, not zero
    }

    [Fact]
    public void EveryMonsterLandsInsideTheRequestedFace()
    {
        var mesh  = MakeSquareMesh();
        var room  = MakeMonsterRoom();
        var zones = new[] { new SpawnZone(new System.Numerics.Vector2(5, 5), 4f) };

        var spawned = MonsterSpawner.Spawn(mesh, 0, room, zones);

        Assert.All(spawned, m =>
            Assert.Equal(0, mesh.FindFaceIndex(m.Position)));
    }

    [Fact]
    public void RoomWithNoMonsterTemplatesSpawnsNothing()
    {
        var mesh = MakeSquareMesh();
        var room = new Room("Test Room", "") { HasMonsters = true, Monsters = [] };
        var zones = new[] { new SpawnZone(new System.Numerics.Vector2(5, 5), 3f) };

        Assert.Empty(MonsterSpawner.Spawn(mesh, 0, room, zones));
    }

    [Fact]
    public void SameSeed_GivesTheSameSpawns()
    {
        var mesh  = MakeSquareMesh();
        var room  = MakeMonsterRoom();
        var zones = new[] { new SpawnZone(new System.Numerics.Vector2(5, 5), 3f) };

        var a = MonsterSpawner.Spawn(mesh, 0, room, zones, new Random(42));
        var b = MonsterSpawner.Spawn(mesh, 0, room, zones, new Random(42));

        Assert.Equal(a.Select(s => s.Position), b.Select(s => s.Position));
    }

    // ── SpawnZoneLayout ───────────────────────────────────────────────────────

    [Fact]
    public void Layout_GivesMonsterFacesOneOrTwoClearingsInsideTheFace()
    {
        var mesh   = MakeSquareMesh();
        var layout = SpawnZoneLayout.Build(mesh, _ => true);

        var zones = layout.GetZones(0);
        Assert.InRange(zones.Count, 1, 2);
        Assert.All(zones, z => Assert.Equal(0, mesh.FindFaceIndex(z.Center)));
    }

    [Fact]
    public void Layout_FacesWhoseRoomHasNoMonsters_GetNoClearings()
        => Assert.Empty(SpawnZoneLayout.Build(MakeSquareMesh(), _ => false).GetZones(0));

    [Fact]
    public void Layout_IsDeterministic_SoClientAndServerAgree()
    {
        // Option A: the server spawns monsters in these clearings, the client draws them. Both
        // build the layout independently from the same navmesh, so it must come out identical.
        var mesh = NavMeshLoader.Load(Path.Combine("Content", "world.json"));
        var a = SpawnZoneLayout.Build(mesh, _ => true);
        var b = SpawnZoneLayout.Build(mesh, _ => true);

        Assert.NotEmpty(a.All);
        Assert.Equal(a.All.SelectMany(f => f.Zones), b.All.SelectMany(f => f.Zones));
        Assert.All(a.All, f => Assert.All(f.Zones, z => Assert.Equal(f.FaceIndex, mesh.FindFaceIndex(z.Center))));
    }
}
