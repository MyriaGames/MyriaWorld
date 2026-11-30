using System.Numerics;
using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Maps;
using Myria.Lib.Core.Entities.Monsters;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Lib.Monsters;
using Myria.Mono.Lib.Navigation;
using Myria.Mono.Lib.Net;
using Myria.Mono.Lib.Simulation;
using Myria.Mono.Lib.Spawning;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// P2: what the Mono realm sends about its WorldSim (Myria.Mono.Lib's Net), plus the pieces it rests
/// on: stable monster ids and the shared world clock.
/// </summary>
[Collection("GameData")]
public class WorldMessagesTests
{
    private static readonly NavMesh Mesh = new(
        [new(0, 0), new(100, 0), new(200, 0), new(0, 100), new(100, 100), new(200, 100)],
        [
            new NavFace { VertexIndices = [0, 1, 4, 3], RoomId = 1, Terrain = "forest" },
            new NavFace { VertexIndices = [1, 2, 5, 4], RoomId = 2, Terrain = "forest" },
        ]);

    private static Monster Goblin() => new(5, "Goblin", new Stats { Strength = 6 }, "", 7) { RespawnSeconds = 60f };
    private static readonly Room Woods  = new("Woods", "") { Id = 1, HasMonsters = true, Monsters = [Goblin()] };
    private static readonly Room Meadow = new("Meadow", "") { Id = 2, HasMonsters = true, Monsters = [Goblin()] };

    private static WorldSim NewSim() => new(Mesh,
        roomById: id => id switch { 1 => Woods, 2 => Meadow, _ => null },
        canEnter: (_, _) => true, rng: new Random(3));

    private static Character Knight()
    {
        var c = new Character("NetTest", new Stats { Strength = 20 }) { Class = CharacterClass.Knight };
        c.CurrentHealth = c.MaxHealth;
        c.CurrentMana   = c.MaxMana;
        return c;
    }

    [Fact]
    public void Monsters_GetUniqueStableIds_AndCanBeTargetedById()
    {
        var sim = NewSim();
        var all = sim.MonstersOnFace(0).Concat(sim.MonstersOnFace(1)).ToList();

        Assert.All(all, m => Assert.True(m.Id > 0));
        Assert.Equal(all.Count, all.Select(m => m.Id).Distinct().Count());
        Assert.Same(all[0], sim.FindMonster(all[0].Id));
        Assert.Null(sim.FindMonster(-1));

        var p = sim.AddPlayer(1, Knight(), new Vector2(10, 10));
        sim.SetTarget(1, all[0].Id);
        Assert.Same(all[0], p.Target);
        sim.SetTarget(1, (int?)null);
        Assert.Null(p.Target);
    }

    [Fact]
    public void Snapshot_HasThePlayer_AndTheMonstersOfItsFaceAndTheNextRoom()
    {
        var sim = NewSim();
        var c = Knight();
        var p = sim.AddPlayer(1, c, new Vector2(10, 20));
        var mine = sim.MonstersOnFace(0);
        sim.SetTarget(1, mine[0]);

        var snap = WorldMessages.Snapshot(sim, p, tick: 7, timeOfDay: 0.5f, lastInputSeq: 3);

        Assert.Equal(7, snap.Tick);
        Assert.Equal(3, snap.LastInputSeq);
        Assert.Equal(10f, snap.Self.X);
        Assert.Equal(20f, snap.Self.Z);
        Assert.Equal(0, snap.Self.Face);
        Assert.Equal(c.CurrentHealth, snap.Self.Hp);
        Assert.Equal(mine[0].Id, snap.Self.TargetId);
        // Its own face's monsters and the next room's (face 1 borders face 0), each with its face.
        var next = sim.MonstersOnFace(1);
        Assert.Equal(mine.Concat(next).Select(m => m.Id).OrderBy(x => x), snap.Monsters.Select(m => m.Id).OrderBy(x => x));
        Assert.All(snap.Monsters, m => Assert.Equal(mine.Any(x => x.Id == m.Id) ? 0 : 1, m.Face));
        Assert.All(snap.Monsters, m => Assert.Equal(5, m.TemplateId));
    }

    [Fact]
    public void Snapshot_HasTheOtherPlayersInRange_NotItself_NotTheFarOnes()
    {
        var sim = NewSim();
        var p    = sim.AddPlayer(1, Knight(), new Vector2(90, 20));
        var near = sim.AddPlayer(2, Knight(), new Vector2(150, 20));                                  // next face, 60 away
        sim.AddPlayer(3, Knight(), new Vector2(90 + WorldMessages.PlayerInterestRadius + 10, 20));   // 90 away: out of range
        near.Character.CurrentHealth = 9;

        var snap = WorldMessages.Snapshot(sim, p, tick: 1, timeOfDay: 0f, lastInputSeq: 0);

        var other = Assert.Single(snap.Players);
        Assert.Equal((2, near.Character.Name, near.Character.Class, 9, 1), (other.Id, other.Name, other.Class, other.Hp, other.Face));
        Assert.Equal(150f, other.X);
    }

    [Fact]
    public void Events_AreFlattened_WithTheMonstersId()
    {
        var m = new SimMonster(Goblin(), new Vector2(1, 1), 0, id: 42);

        var dmg = WorldMessages.Event(new MonsterDamagedEvent(1, m, 17, DamageSource.AutoAttack, Crit: true))!;
        Assert.Equal(NetEventKind.MonsterDamaged, dmg.Kind);
        Assert.Equal(42, dmg.MonsterId);
        Assert.Equal(17, dmg.Amount);
        Assert.True(dmg.Crit);
        Assert.Equal("AutoAttack", dmg.Code);

        var face = WorldMessages.Event(new FaceChangedEvent(1, 3, 4))!;
        Assert.Equal((4, 3L), (face.Count, face.Amount));

        Assert.Equal(NetEventKind.Dodged, WorldMessages.Event(new DodgedEvent(1, m))!.Kind);
        Assert.Equal(NetEventKind.PlayerDied, WorldMessages.Event(new PlayerDiedEvent(1))!.Kind);
        Assert.True(WorldMessages.ChangesCharacter(new PlayerDiedEvent(1)));
        Assert.False(WorldMessages.ChangesCharacter(new DodgedEvent(1, m)));
    }

    [Fact]
    public void Clock_WrapsAndKnowsNight()
    {
        var clock = new WorldClock(0.5f);
        Assert.False(clock.IsNight);

        clock.Advance(WorldClock.SecondsPerDay * 0.4f);   // 0.9
        Assert.True(clock.IsNight);
        Assert.Equal(0.9f, clock.TimeOfDay, 3);

        clock.Advance(WorldClock.SecondsPerDay * 0.2f);   // wraps to 0.1
        Assert.Equal(0.1f, clock.TimeOfDay, 3);
        clock.Set(-0.25f);
        Assert.Equal(0.75f, clock.TimeOfDay, 3);
    }
}
