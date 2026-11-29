using System.Numerics;
using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Maps;
using Myria.Lib.Core.Entities.Monsters;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Lib.Characters;
using Myria.Mono.Lib.Monsters;
using Myria.Mono.Lib.Navigation;
using Myria.Mono.Lib.Net;
using Myria.Mono.Lib.Simulation;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// P2, the online client's mirror of the realm's world: own movement predicted with the realm's
/// rule and corrected, monsters interpolated, the realm's events turned back into sim events, and
/// the realm's character copied into the one the client holds.
/// </summary>
[Collection("GameData")]
public class WorldReplicaTests
{
    // Face 0: Royas (room 1, a waypoint city), x 0..100. Face 1: woods (room 2), x 100..200.
    private static readonly NavMesh Mesh = new(
        [new(0, 0), new(100, 0), new(200, 0), new(0, 100), new(100, 100), new(200, 100)],
        [
            new NavFace { VertexIndices = [0, 1, 4, 3], RoomId = 1, Terrain = "city" },
            new NavFace { VertexIndices = [1, 2, 5, 4], RoomId = 2, Terrain = "forest" },
        ]);

    private static readonly Room Locked = new("Locked woods", "") { Id = 2 };
    private bool _woodsOpen = true;

    private static Monster Goblin() => new(5, "Goblin", new Stats { Strength = 6 }, "", 7);

    private WorldReplica NewReplica(Character? c = null, Vector2? start = null) => new(Mesh,
        roomById: id => id == 2 ? Locked : null,
        canEnter: (_, room) => room != Locked || _woodsOpen,
        monsterTemplate: id => id == 5 ? Goblin() : null,
        waypoints: Waypoints.Build(Mesh),
        playerId: 1, character: c ?? Knight(), start: start ?? new Vector2(50, 50), timeOfDay: 0.4f);

    private static Character Knight()
    {
        var c = new Character("ReplicaTest", new Stats { Strength = 10 }) { Class = CharacterClass.Knight };
        c.CurrentHealth = c.MaxHealth;
        c.CurrentMana   = c.MaxMana;
        return c;
    }

    private static WorldSnapshot Snap(float x, float z, int face = 0, int seq = 0, bool dead = false, int hp = 50,
                                      int? target = null, params MonsterState[] monsters) =>
        new(1, 0.5f, seq,
            new PlayerState(x, z, 0f, face, hp, 100, 10, 20, dead, target, false, new() { ["strike"] = 1f }, [], [1]),
            monsters.ToList(), []);

    private static MonsterState Mob(int id, float x, float z, int hp = 30) => new(id, 5, x, z, 0f, hp, 30, 0, false, false, 0f);

    // ── Prediction ────────────────────────────────────────────────────────────

    [Fact]
    public void Moving_IsPredictedAtOnce_AndInputsAreNumberedOnlyOnChange()
    {
        var r = NewReplica();
        var first = r.SetMoveDirection(new Vector2(1, 0));
        Assert.Equal(new InputMessage(1, 1f, 0f), first);
        Assert.Null(r.SetMoveDirection(new Vector2(2, 0)));      // same direction once normalized

        r.Tick(0.5f);
        Assert.Equal(50 + SimPlayer.MoveSpeed * 0.5f, r.Player.Position.X, 3);

        Assert.Equal(2, r.SetMoveDirection(Vector2.Zero)!.Seq);
    }

    [Fact]
    public void Prediction_UsesTheRealmsRoomRule_AndReportsTheRefusal()
    {
        _woodsOpen = false;
        var r = NewReplica(start: new Vector2(99, 50));
        r.SetMoveDirection(new Vector2(1, 0));
        r.Tick(0.5f);

        Assert.Equal(99, r.Player.Position.X, 3);
        Assert.Contains(r.DrainEvents(), e => e is MoveDeniedEvent d && d.Room == Locked);
    }

    [Fact]
    public void Correction_SnapsWhenFarOff_BlendsWhenStanding()
    {
        var r = NewReplica();
        r.ApplySnapshot(Snap(70, 50));                  // 20 away: a jump (teleport, respawn)
        r.Tick(0.01f);
        Assert.Equal(70, r.Player.Position.X, 3);

        r.ApplySnapshot(Snap(72, 50));                  // small: blended over a few frames
        r.Tick(0.05f);
        Assert.InRange(r.Player.Position.X, 70.1f, 71.99f);
        for (int i = 0; i < 30; i++) r.Tick(0.05f);
        Assert.Equal(72, r.Player.Position.X, 1);
    }

    [Fact]
    public void Correction_WhileMoving_OnlyFixesBigErrors()
    {
        var r = NewReplica();
        r.SetMoveDirection(new Vector2(1, 0));
        r.Tick(0.2f);                                   // predicted ahead of the realm
        float predicted = r.Player.Position.X;
        r.ApplySnapshot(Snap(predicted - 1f, 50, seq: 1));   // the realm lags a little: no tug-back
        r.Tick(0.0001f);
        Assert.Equal(predicted, r.Player.Position.X, 2);
    }

    [Fact]
    public void CrossingAFace_RaisesFaceChanged_FromThePrediction()
    {
        var r = NewReplica(start: new Vector2(99, 50));
        r.SetMoveDirection(new Vector2(1, 0));
        r.Tick(0.5f);
        Assert.Contains(r.DrainEvents(), e => e is FaceChangedEvent { FromFace: 0, ToFace: 1 });
        Assert.Equal(1, r.Player.Face);
    }

    // ── Snapshots ─────────────────────────────────────────────────────────────

    [Fact]
    public void Snapshot_SetsVitals_Cooldowns_Waypoints_AndTheTarget()
    {
        var c = Knight();
        var r = NewReplica(c);
        r.ApplySnapshot(Snap(50, 50, hp: 42, target: 7, monsters: Mob(7, 60, 50)));

        Assert.Equal(42, c.CurrentHealth);
        Assert.Equal(10, c.CurrentMana);
        Assert.Equal(1f, r.Player.Cooldowns["strike"]);
        Assert.Contains(1, r.Player.DiscoveredWaypoints);
        Assert.Equal(7, r.Player.Target?.Id);
        Assert.Equal(0.5f, r.Clock.TimeOfDay, 3);
    }

    [Fact]
    public void Monsters_AreMirrored_Interpolated_AndDroppedWhenGone()
    {
        var r = NewReplica();
        r.ApplySnapshot(Snap(50, 50, monsters: Mob(7, 60, 50)));
        var goblin = Assert.Single(r.MonstersOnFace(0));
        Assert.Equal(7, goblin.Id);
        Assert.Equal("Goblin", goblin.Data.Name);
        Assert.Empty(r.MonstersOnFace(1));

        r.ApplySnapshot(Snap(50, 50, monsters: Mob(7, 62, 50, hp: 12)));   // walked 2 units
        Assert.Equal(12, goblin.Data.CurrentHealth);
        r.Tick(0.02f);
        Assert.InRange(goblin.Position.X, 60.01f, 61.99f);                 // on its way, not there yet
        for (int i = 0; i < 30; i++) r.Tick(0.05f);
        Assert.Equal(62, goblin.Position.X, 1);

        r.ApplySnapshot(Snap(50, 50));                                       // gone from the face
        Assert.Empty(r.MonstersOnFace(0));
        Assert.Null(r.FindMonster(7));
    }

    // ── Other players (P3) ────────────────────────────────────────────────────

    private static OtherPlayerState Ally(int id, float x, float z, int hp = 80, bool dead = false) =>
        new(id, $"Ally{id}", "Knight", 3, x, z, 0f, 0, hp, 100, dead, 7, true);

    [Fact]
    public void OtherPlayers_AreMirrored_Interpolated_AndDroppedWhenOutOfRange()
    {
        var r = NewReplica();
        r.ApplySnapshot(Snap(50, 50) with { Players = [Ally(2, 60, 50)] });
        var ally = Assert.Single(r.OtherPlayers);
        Assert.Equal(("Ally2", "Knight", 3, 80, 7, true), (ally.Name, ally.Class, ally.Level, ally.Hp, ally.TargetId, ally.Attacking));
        Assert.Equal(60, ally.Position.X, 3);                               // first sight: where they are

        r.ApplySnapshot(Snap(50, 50) with { Players = [Ally(2, 62, 50, hp: 40)] });
        Assert.Same(ally, Assert.Single(r.OtherPlayers));
        Assert.Equal(40, ally.Hp);
        r.Tick(0.02f);
        Assert.InRange(ally.Position.X, 60.01f, 61.99f);                    // walking, smoothed
        for (int i = 0; i < 30; i++) r.Tick(0.05f);
        Assert.Equal(62, ally.Position.X, 1);

        r.ApplySnapshot(Snap(50, 50) with { Players = [Ally(2, 90, 50)] }); // far jump (travel): snaps
        Assert.Equal(90, ally.Position.X, 3);

        r.ApplySnapshot(Snap(50, 50));                                       // out of range
        Assert.Empty(r.OtherPlayers);
    }

    [Fact]
    public void OtherPlayers_NeverIncludeTheLocalPlayer()
    {
        var r = NewReplica();
        r.ApplySnapshot(Snap(50, 50) with { Players = [Ally(1, 50, 50), Ally(3, 55, 50)] });
        Assert.Equal(3, Assert.Single(r.OtherPlayers).Id);
    }

    // ── Events ────────────────────────────────────────────────────────────────

    [Fact]
    public void RealmEvents_BecomeSimEvents_AboutTheMirroredMonsters()
    {
        var r = NewReplica();
        r.ApplySnapshot(Snap(50, 50, monsters: Mob(7, 60, 50)));
        r.ApplyEvents([
            new NetEvent(NetEventKind.MonsterDamaged, 7, 15, Crit: true, Code: "AutoAttack"),
            new NetEvent(NetEventKind.Dodged, 7),
            new NetEvent(NetEventKind.MonsterKilled, 7, 25, Items: [new LootLine("item.bone", 2)], Quests: ["q.first"], Text: "Brom"),
            new NetEvent(NetEventKind.MonsterDamaged, 999, 5),                 // unknown monster: skipped
            new NetEvent(NetEventKind.FaceChanged, Count: 1),                  // predicted locally: skipped
            new NetEvent(NetEventKind.WaypointDiscovered, Count: 1, Text: "Royas"),
        ]);
        var events = r.DrainEvents();

        var dmg = Assert.Single(events.OfType<MonsterDamagedEvent>());
        Assert.Equal((7, 15, true), (dmg.Monster.Id, dmg.Damage, dmg.Crit));
        Assert.Single(events.OfType<DodgedEvent>());
        var kill = Assert.Single(events.OfType<RemoteKillEvent>());
        Assert.Equal(25, kill.Summary.Xp);
        Assert.Equal([new LootLine("item.bone", 2)], kill.Summary.Loot);
        Assert.Equal("Brom", kill.Summary.LootMaster);
        Assert.Equal("Royas", Assert.Single(events.OfType<WaypointDiscoveredEvent>()).Waypoint.Name);
        Assert.DoesNotContain(events, e => e is FaceChangedEvent);
    }

    [Fact]
    public void Dying_StopsMovement_AndARevivalSnapsToTheRealm()
    {
        var r = NewReplica();
        r.SetMoveDirection(new Vector2(1, 0));
        r.ApplyEvents([new NetEvent(NetEventKind.PlayerDied)]);
        Assert.True(r.Player.IsDead);
        Assert.Contains(r.DrainEvents(), e => e is PlayerDiedEvent);
        Assert.Null(r.SetMoveDirection(new Vector2(1, 0)));                // can't move while dead

        r.ApplySnapshot(Snap(52, 50, dead: true));
        r.ApplySnapshot(Snap(80, 50, dead: false));                         // respawned at a shrine
        Assert.False(r.Player.IsDead);
        Assert.Equal(80, r.Player.Position.X, 3);
    }

    // ── Character ─────────────────────────────────────────────────────────────

    [Fact]
    public void CharacterUpdate_IsCopiedIntoTheSameObject()
    {
        var c = Knight();
        var r = NewReplica(c);
        var fresh = Knight();
        fresh.Level = 4;
        fresh.Experience = 123;
        fresh.ActiveEffects.Add(new Myria.Lib.Core.Entities.Effects.ActiveEffect { DefinitionId = "x", TurnsRemaining = 2 });

        r.ApplyCharacter(CharacterJson.Serialize(fresh));

        Assert.Same(c, r.Player.Character);
        Assert.Equal(4, c.Level);
        Assert.Equal(123, c.Experience);
    }

    [Fact]
    public void CharacterSync_RefillsReadOnlyCollections()
    {
        var target = Knight();
        target.ActiveEffects.Add(new Myria.Lib.Core.Entities.Effects.ActiveEffect { DefinitionId = "old" });
        var source = Knight();
        source.ActiveEffects.Add(new Myria.Lib.Core.Entities.Effects.ActiveEffect { DefinitionId = "new" });

        CharacterSync.CopyInto(target, source);

        Assert.Equal("new", Assert.Single(target.ActiveEffects).DefinitionId);
    }
}
