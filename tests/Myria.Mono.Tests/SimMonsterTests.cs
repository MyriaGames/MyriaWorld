using System.Numerics;
using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Effects;
using Myria.Lib.Core.Entities.Monsters;
using Myria.Mono.Lib.Monsters;
using Myria.Mono.Lib.Navigation;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// Monster behaviour in Myria.Mono.Lib (P0, option A): the same code runs offline in the client and
/// authoritatively on the Mono realm, so it's pinned here without any graphics.
/// </summary>
public class SimMonsterTests
{
    // Face 0: x 0..100, z 0..100 (the monster's home). Face 1: x 100..200 (somewhere else).
    private static readonly NavMesh Mesh = new(
        [new(0, 0), new(100, 0), new(200, 0), new(0, 100), new(100, 100), new(200, 100)],
        [
            new NavFace { VertexIndices = [0, 1, 4, 3] },
            new NavFace { VertexIndices = [1, 2, 5, 4] },
        ]);

    private static SimMonster NewMonster(Vector2 at, float respawnSeconds = 5f)
    {
        var template = new Monster(1, "Goblin", new Stats { Strength = 8 }, "", 5) { RespawnSeconds = respawnSeconds };
        return new SimMonster(template, at, spawnFace: 0);
    }

    private static bool Step(SimMonster m, float dt, List<int> hits, params AiTarget[] targets)
        => m.Update(dt, targets, Mesh, id => hits.Add(id));

    [Fact]
    public void StaysIdle_UntilATargetComesWithinAggroRange()
    {
        var m = NewMonster(new(50, 50));
        Step(m, 0.1f, new(), new AiTarget(1, new(50 + SimMonster.AggroRadius + 1, 50)));
        Assert.Equal(MonsterAiState.Idle, m.State);

        Step(m, 0.1f, new(), new AiTarget(1, new(50 + SimMonster.AggroRadius - 1, 50)));
        Assert.Equal(MonsterAiState.Aggroed, m.State);
        Assert.Equal(1, m.TargetId);
    }

    [Fact]
    public void AggrosOnTheNearestOfSeveralTargets()
    {
        var m = NewMonster(new(50, 50));
        Step(m, 0.1f, new(), new AiTarget(7, new(58, 50)), new AiTarget(9, new(53, 50)));
        Assert.Equal(9, m.TargetId);
    }

    [Fact]
    public void KeepsChasingItsTarget_EvenIfSomeoneElseIsCloser()
    {
        // Two players fighting the same monster: it doesn't flip-flop every tick.
        var m = NewMonster(new(50, 50));
        Step(m, 0.1f, new(), new AiTarget(1, new(55, 50)));
        Step(m, 0.1f, new(), new AiTarget(1, new(57, 50)), new AiTarget(2, new(51, 50)));
        Assert.Equal(1, m.TargetId);
    }

    [Fact]
    public void ChasesTowardTheTarget()
    {
        var m = NewMonster(new(50, 50));
        var target = new AiTarget(1, new(58, 50));
        Step(m, 0.1f, new(), target);            // aggro
        Step(m, 1f, new(), target);              // chase for a second
        Assert.Equal(50 + SimMonster.MoveSpeed, m.Position.X, 3);
        Assert.Equal(50, m.Position.Y, 3);
    }

    [Fact]
    public void NeverLeavesItsSpawnFace()
    {
        var m = NewMonster(new(99, 50));
        var target = new AiTarget(1, new(106, 50)); // across the edge, on face 1
        Step(m, 0.1f, new(), target);
        for (int i = 0; i < 20; i++) Step(m, 0.5f, new(), target);
        Assert.Equal(0, Mesh.FindFaceIndex(m.Position));
    }

    [Fact]
    public void GivesUp_PastLeashRange_OrWhenTheTargetIsGone()
    {
        var m = NewMonster(new(50, 50));
        Step(m, 0.1f, new(), new AiTarget(1, new(55, 50)));
        Step(m, 0.1f, new(), new AiTarget(1, new(50 + SimMonster.LeashRadius + 1, 50)));
        Assert.Equal(MonsterAiState.Idle, m.State);
        Assert.Null(m.TargetId);

        Step(m, 0.1f, new(), new AiTarget(1, new(55, 50)));
        Step(m, 0.1f, new()); // target logged off / died
        Assert.Equal(MonsterAiState.Idle, m.State);
    }

    [Fact]
    public void AttacksItsTarget_OncePerAttackInterval_InMeleeRange()
    {
        var m = NewMonster(new(50, 50));
        var hits = new List<int>();
        var target = new AiTarget(4, new(51, 50)); // within AttackRadius
        Step(m, 0.1f, hits, target);               // aggro
        Step(m, SimMonster.AttackInterval - 0.1f, hits, target);
        Assert.Empty(hits);
        Step(m, 0.2f, hits, target);
        Assert.Single(hits);
        Assert.Equal(4, hits[0]);
    }

    [Fact]
    public void Stunned_DoesNothing()
    {
        var m = NewMonster(new(50, 50));
        m.Data.ActiveEffects.Add(new ActiveEffect { DefinitionId = "stun_short", Type = EffectType.Stun, TurnsRemaining = 2 });
        Step(m, 1f, new(), new AiTarget(1, new(52, 50)));
        Assert.Equal(MonsterAiState.Idle, m.State);
    }

    [Fact]
    public void Dead_RespawnsAtItsSpawnPoint_WithFullHealth_AfterRespawnSeconds()
    {
        var m = NewMonster(new(50, 50), respawnSeconds: 3f);
        var target = new AiTarget(1, new(58, 50));
        Step(m, 0.1f, new(), target);
        Step(m, 1f, new(), target);               // moved away from spawn
        m.Data.ActiveEffects.Add(new ActiveEffect { DefinitionId = "poison_weak", Type = EffectType.Poison, TurnsRemaining = 3, Magnitude = 4 });
        m.EffectSourceId = 9;
        m.Data.CurrentHealth = 0;

        Assert.False(Step(m, 2f, new(), target));
        Assert.Equal(MonsterAiState.Dead, m.State);
        Assert.True(m.IsRespawning);

        Assert.True(Step(m, 1.5f, new(), target)); // reports the respawn
        Assert.Equal(MonsterAiState.Idle, m.State);
        Assert.Equal(m.Data.MaxHealth, m.Data.CurrentHealth);
        Assert.Equal(new Vector2(50, 50), m.Position);
        Assert.Empty(m.Data.ActiveEffects);  // effects end with the monster's death
        Assert.Null(m.EffectSourceId);
    }

    [Fact]
    public void Deaggro_ForgetsTheTarget_AndAllThreat()
    {
        var m = NewMonster(new(50, 50));
        Step(m, 0.1f, new(), new AiTarget(1, new(55, 50)));
        m.AddThreat(1, 2f);
        m.Deaggro();
        Assert.Equal(MonsterAiState.Idle, m.State);
        Assert.Null(m.TargetId);
        Assert.Empty(m.Threat);
    }

    // ── Threat (P3: Lib's aggro rule, per monster) ────────────────────────────

    [Fact]
    public void Threat_DecidesTheTarget_TheMostWins_TiesKeepTheCurrentOne()
    {
        var m = NewMonster(new(50, 50));
        var tank = new AiTarget(1, new(52, 50));
        var mage = new AiTarget(2, new(51, 50));
        m.AddThreat(1, 1f);
        Step(m, 0.1f, new(), tank, mage);
        Assert.Equal(1, m.TargetId);           // threat beats being nearer

        m.AddThreat(2, 1f);                    // a tie: stays on the tank
        Step(m, 0.1f, new(), tank, mage);
        Assert.Equal(1, m.TargetId);

        m.AddThreat(2, 0.5f);                  // more: turns on the mage
        Step(m, 0.1f, new(), tank, mage);
        Assert.Equal(2, m.TargetId);

        m.AddThreat(1, 2.5f);                  // the tank's taunt takes it back
        Step(m, 0.1f, new(), tank, mage);
        Assert.Equal(1, m.TargetId);
    }

    [Fact]
    public void AnIdleMonster_AttackedFromRange_TurnsOnTheAttacker()
    {
        var m = NewMonster(new(50, 50));
        var archer = new AiTarget(3, new(50 + SimMonster.AggroRadius + 4, 50));   // past aggro range
        Step(m, 0.1f, new(), archer);
        Assert.Equal(MonsterAiState.Idle, m.State);

        m.AddThreat(3, 1f);
        Step(m, 0.1f, new(), archer);
        Assert.Equal((MonsterAiState.Aggroed, (int?)3), (m.State, m.TargetId));
    }

    [Fact]
    public void Threat_OutOfReach_DoesntCount_AndWithNobodyLeftTheFightIsForgotten()
    {
        var m = NewMonster(new(50, 50));
        m.AddThreat(1, 5f);
        m.AddThreat(2, 1f);
        var farAway = new AiTarget(1, new(50 + SimMonster.LeashRadius + 1, 50));
        var near    = new AiTarget(2, new(53, 50));
        Step(m, 0.1f, new(), farAway, near);
        Assert.Equal(2, m.TargetId);           // the bigger threat is out of reach

        Step(m, 0.1f, new(), farAway);         // nobody within reach: reset
        Assert.Equal(MonsterAiState.Idle, m.State);
        Assert.Empty(m.Threat);
    }

    [Fact]
    public void Forget_DropsOnePlayer_AndStopsChasingThem()
    {
        var m = NewMonster(new(50, 50));
        m.AddThreat(1, 3f);
        m.AddThreat(2, 1f);
        Step(m, 0.1f, new(), new AiTarget(1, new(52, 50)), new AiTarget(2, new(53, 50)));
        Assert.Equal(1, m.TargetId);

        m.Forget(1);
        Assert.Null(m.TargetId);
        Assert.False(m.Threat.ContainsKey(1));
        Step(m, 0.1f, new(), new AiTarget(1, new(52, 50)), new AiTarget(2, new(53, 50)));
        Assert.Equal(2, m.TargetId);
    }

    [Fact]
    public void ADeadMonster_TakesNoThreat_AndRespawnsWithNone()
    {
        var m = NewMonster(new(50, 50), respawnSeconds: 1f);
        m.AddThreat(1, 1f);
        m.Data.CurrentHealth = 0;
        m.AddThreat(2, 1f);
        Assert.False(m.Threat.ContainsKey(2));

        Step(m, 0.5f, new());
        Step(m, 0.6f, new());                  // respawned
        Assert.True(m.IsAlive);
        Assert.Empty(m.Threat);
    }

    [Fact]
    public void UsesAClone_NeverTheSharedTemplate()
    {
        var template = new Monster(1, "Goblin", new Stats { Strength = 8 }, "", 5);
        var m = new SimMonster(template, new(50, 50), 0);
        m.Data.CurrentHealth = 0;
        Assert.NotEqual(0, template.CurrentHealth);
    }
}
