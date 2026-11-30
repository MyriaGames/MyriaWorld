using System.Numerics;
using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Maps;
using Myria.Lib.Core.Entities.Monsters;
using Myria.Mono.Lib.Spawning;
using Myria.Mono.Lib.Navigation;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// Monster spawning: spread over the whole room, each kind in its own large area of it
/// (<see cref="SpawnAreas"/>), as many as the room's size calls for. Pure data logic, so checked
/// directly instead of by eyeballing a live session.
/// </summary>
public class MonsterSpawnerTests
{
    // A single square face spanning (0,0)-(120,120): about the size of a real monster room.
    private static NavMesh MakeSquareMesh(float size = 120f)
    {
        var verts = new Vector2[] { new(0, 0), new(size, 0), new(size, size), new(0, size) };
        var face  = new NavFace { VertexIndices = [0, 1, 2, 3], RoomId = 1 };
        return new NavMesh(verts, [face]);
    }

    private static Monster Kind(int id, string name) => new(id, name, new Stats { Strength = 8 }, "", 5);

    private static Room MakeMonsterRoom(params Monster[] kinds)
        => new("Test Room", "") { HasMonsters = true, Monsters = kinds.Length > 0 ? [.. kinds] : [Kind(1, "Goblin")] };

    [Fact]
    public void TheCount_FollowsTheRoomsSize()
    {
        Assert.Equal(MonsterSpawner.MinPerFace, MonsterSpawner.CountFor(100f));
        Assert.Equal(MonsterSpawner.MaxPerFace, MonsterSpawner.CountFor(1_000_000f));
        Assert.True(MonsterSpawner.CountFor(14_000f) > MonsterSpawner.CountFor(9_000f));

        var mesh = MakeSquareMesh();   // 14,400 square units
        Assert.Equal(MonsterSpawner.CountFor(14_400f), MonsterSpawner.Spawn(mesh, 0, MakeMonsterRoom(), new Random(1)).Count);
    }

    [Fact]
    public void EveryMonsterLandsInsideTheRequestedFace()
    {
        var mesh = MakeSquareMesh();
        var spawned = MonsterSpawner.Spawn(mesh, 0, MakeMonsterRoom(Kind(1, "A"), Kind(2, "B"), Kind(3, "C")), new Random(3));
        Assert.All(spawned, m => Assert.Equal(0, mesh.FindFaceIndex(m.Position)));
    }

    [Fact]
    public void OneKind_SpreadsOverTheWholeRoom_NotOneSpot()
    {
        var mesh = MakeSquareMesh();
        var spawned = Enumerable.Range(0, 5).SelectMany(s => MonsterSpawner.Spawn(mesh, 0, MakeMonsterRoom(), new Random(s))).ToList();
        // Monsters in all four quarters of the room (the old clearings had a 6.5-unit radius).
        Assert.Contains(spawned, m => m.Position is { X: < 60, Y: < 60 });
        Assert.Contains(spawned, m => m.Position is { X: >= 60, Y: < 60 });
        Assert.Contains(spawned, m => m.Position is { X: < 60, Y: >= 60 });
        Assert.Contains(spawned, m => m.Position is { X: >= 60, Y: >= 60 });
    }

    [Fact]
    public void EachKind_SpawnsInItsOwnArea_AndTheAreasAreLarge()
    {
        var mesh = MakeSquareMesh();
        var room = MakeMonsterRoom(Kind(1, "Wolf"), Kind(2, "Boar"));
        var areas = SpawnAreas.For(mesh, 0, room);
        Assert.Equal([1, 2], areas.Select(a => a.MonsterId));
        Assert.True(Vector2.Distance(areas[0].Anchor, areas[1].Anchor) > 60f);   // far apart: big halves

        var spawned = Enumerable.Range(0, 10).SelectMany(s => MonsterSpawner.Spawn(mesh, 0, room, new Random(s))).ToList();
        Assert.All(spawned, m => Assert.Equal(m.Template.Id, SpawnAreas.AreaOf(areas, m.Position)));
        Assert.Contains(spawned, m => m.Template.Id == 1);
        Assert.Contains(spawned, m => m.Template.Id == 2);

        // Each area covers a good share of the room: sample the face.
        var rng = new Random(9);
        var samples = Enumerable.Range(0, 2000).Select(_ => new Vector2(rng.NextSingle() * 120, rng.NextSingle() * 120)).ToList();
        Assert.All(areas, a => Assert.InRange(samples.Count(p => SpawnAreas.AreaOf(areas, p) == a.MonsterId) / 2000f, 0.2f, 0.8f));
    }

    [Fact]
    public void RoomWithNoMonsterTemplatesSpawnsNothing()
    {
        var room = new Room("Test Room", "") { HasMonsters = true, Monsters = [] };
        Assert.Empty(MonsterSpawner.Spawn(MakeSquareMesh(), 0, room));
        Assert.Empty(SpawnAreas.For(MakeSquareMesh(), 0, room));
    }

    [Fact]
    public void SameSeed_GivesTheSameSpawns()
    {
        var mesh = MakeSquareMesh();
        var room = MakeMonsterRoom(Kind(1, "A"), Kind(2, "B"));
        var a = MonsterSpawner.Spawn(mesh, 0, room, new Random(42));
        var b = MonsterSpawner.Spawn(mesh, 0, room, new Random(42));
        Assert.Equal(a.Select(s => (s.Template.Id, s.Position)), b.Select(s => (s.Template.Id, s.Position)));
    }

    [Fact]
    public void Areas_AreDeterministic_OnTheRealMap_SoClientAndRealmAgree()
    {
        var mesh = WorldData.LoadNavMesh();
        var room = MakeMonsterRoom(Kind(1, "A"), Kind(2, "B"), Kind(3, "C"));
        var faces = Enumerable.Range(0, mesh.Faces.Length).Where(f => mesh.Faces[f].RoomId is not null).Take(20).ToList();
        foreach (int f in faces)
        {
            var a = SpawnAreas.For(mesh, f, room);
            Assert.Equal(a, SpawnAreas.For(mesh, f, room));
            Assert.All(a, x => Assert.Equal(f, mesh.FindFaceIndex(x.Anchor)));
        }
    }
}
