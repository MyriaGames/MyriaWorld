using System.Numerics;
using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Items;
using Myria.Lib.Core.Entities.Effects;
using Myria.Lib.Core.Entities.Maps;
using Myria.Lib.Core.Entities.Monsters;
using Myria.Lib.Core.Entities.Skills;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Lib.Combat;
using Myria.Mono.Lib.Monsters;
using Myria.Mono.Lib.Navigation;
using Myria.Mono.Lib.Net;
using Myria.Mono.Lib.Simulation;
using Myria.Mono.Lib.Spawning;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// The world simulation host (P0, option A). Offline Mono runs it in-process; the Mono realm will
/// run it for everyone, so this includes the case option A exists for: two players, one monster.
/// </summary>
[Collection("GameData")]
public class WorldSimTests
{
    // Face 0: x 0..100 (room 1, monsters, "forest"). Face 1: x 100..200 (room 2, no monsters).
    // Face 2: x 200..300 (room 3, "grass" plains with monsters: night only).
    private static readonly NavMesh Mesh = new(
        [new(0, 0), new(100, 0), new(200, 0), new(300, 0), new(0, 100), new(100, 100), new(200, 100), new(300, 100)],
        [
            new NavFace { VertexIndices = [0, 1, 5, 4], RoomId = 1, Terrain = "forest" },
            new NavFace { VertexIndices = [1, 2, 6, 5], RoomId = 2, Terrain = "forest" },
            new NavFace { VertexIndices = [2, 3, 7, 6], RoomId = 3, Terrain = "grass" },
        ]);

    private static Monster Goblin() => new(5, "Goblin", new Stats { Strength = 6 }, "", 7) { RespawnSeconds = 60f };

    private static readonly Room MonsterRoom = new("Woods", "") { HasMonsters = true, Monsters = [Goblin()] };
    private static readonly Room SafeRoom    = new("Town", "");
    private static readonly Room PlainsRoom  = new("Plains", "") { HasMonsters = true, Monsters = [Goblin()] };

    private bool _room2Open = true;

    private WorldSim NewSim() => new(Mesh,
        roomById: id => id switch { 1 => MonsterRoom, 2 => SafeRoom, 3 => PlainsRoom, _ => null },
        canEnter: (_, room) => room != SafeRoom || _room2Open,
        rng:      new Random(1));

    private static Character Knight(string name = "SimTest")
    {
        var c = new Character(name, new Stats { Strength = 30, Endurance = 10 }) { Class = CharacterClass.Knight };
        c.CurrentHealth = c.MaxHealth;
        c.CurrentMana   = c.MaxMana;
        return c;
    }

    /// <summary>Stands the player right next to a monster (in melee range).</summary>
    private static void PlaceNextTo(WorldSim sim, int playerId, SimMonster m)
        => sim.Teleport(playerId, m.Position + new Vector2(1f, 0f));

    private static List<SimEvent> TickFor(WorldSim sim, float seconds, float step = 0.1f)
    {
        var events = new List<SimEvent>();
        for (float t = 0; t < seconds; t += step) { sim.Tick(step); events.AddRange(sim.DrainEvents()); }
        return events;
    }

    // ── Movement ──────────────────────────────────────────────────────────────

    [Fact]
    public void Moves_AtMoveSpeed_AndReportsCrossingIntoAnotherFace()
    {
        var sim = NewSim();
        var p = sim.AddPlayer(1, Knight(), new Vector2(99, 50));
        sim.SetMoveDirection(1, new Vector2(1, 0));

        sim.Tick(0.5f);

        Assert.Equal(99 + SimPlayer.MoveSpeed * 0.5f, p.Position.X, 3);
        Assert.Equal(1, p.Face);
        Assert.Contains(sim.DrainEvents(), e => e is FaceChangedEvent { FromFace: 0, ToFace: 1 });
    }

    [Fact]
    public void Movement_IntoARoomTheCharacterCantEnter_IsRefused()
    {
        _room2Open = false;
        var sim = NewSim();
        var p = sim.AddPlayer(1, Knight(), new Vector2(99, 50));
        sim.SetMoveDirection(1, new Vector2(1, 0));

        sim.Tick(0.5f);

        Assert.Equal(99, p.Position.X, 3);
        Assert.Equal(0, p.Face);
        Assert.Contains(sim.DrainEvents(), e => e is MoveDeniedEvent d && d.Room == SafeRoom);
    }

    // ── Spawning ──────────────────────────────────────────────────────────────

    [Fact]
    public void MonstersSpawnOnce_PerFace_AndPlainsByDayToo()
    {
        var sim = NewSim();
        var first = sim.MonstersOnFace(0);
        Assert.NotEmpty(first);
        Assert.Same(first, sim.MonstersOnFace(0));
        Assert.Empty(sim.MonstersOnFace(1));        // room without monsters

        Assert.NotEmpty(sim.MonstersOnFace(2));     // open plains: no longer only at night
    }

    // ── Combat ────────────────────────────────────────────────────────────────

    [Fact]
    public void AutoAttack_KillsTheTarget_PaysTheKiller_AndClearsTheTarget()
    {
        var sim = NewSim();
        var c = Knight();
        var p = sim.AddPlayer(1, c, new Vector2(10, 10));
        var m = sim.MonstersOnFace(0)[0];
        m.Data.CurrentHealth = 1;
        PlaceNextTo(sim, 1, m);

        sim.SetTarget(1, m);
        sim.StartAutoAttack(1);
        var events = TickFor(sim, 5f);

        var kill = Assert.Single(events.OfType<MonsterKilledEvent>());
        Assert.Equal(1, kill.PlayerId);
        Assert.Same(m, kill.Monster);
        Assert.Equal(7, kill.Reward.Xp);
        Assert.Null(p.Target);
        Assert.False(p.AutoAttacking);
    }

    [Fact]
    public void Skill_Refusals_AndQueueingUntilInRange()
    {
        var sim = NewSim();
        var c = Knight();
        var p = sim.AddPlayer(1, c, new Vector2(10, 10));
        var skill = new Skill { Id = "strike", Target = SkillTarget.SingleEnemy, ManaCost = 1, Damage = 10f, Type = SkillType.Physical };

        Assert.Equal(SkillUse.NoTarget, sim.UseSkill(1, skill));

        var m = sim.MonstersOnFace(0)[0];
        // Out of reach but on the same face (the face is 100 wide; clearings sit inside it).
        var away = m.Position.X > 50 ? new Vector2(-25f, 0f) : new Vector2(25f, 0f);
        sim.Teleport(1, m.Position + away);
        sim.SetTarget(1, m);

        Assert.Equal(SkillUse.Queued, sim.UseSkill(1, skill));
        Assert.True(p.AutoMoving);

        var events = TickFor(sim, 6f);
        Assert.Contains(events, e => e is SkillCastEvent);   // walked into range and cast
        Assert.False(p.AutoMoving);

        c.CurrentMana = 0;                                   // set right before: regen would refill it
        Assert.Equal(SkillUse.NotEnoughMana, sim.UseSkill(1, skill));
    }

    [Fact]
    public void ManaRegenerates_OnlyWithoutATarget()
    {
        var sim = NewSim();
        var c = Knight();
        sim.AddPlayer(1, c, new Vector2(150, 50)); // safe room, no monsters around
        c.CurrentMana = 0;

        TickFor(sim, 3.05f, 0.05f);
        Assert.True(c.CurrentMana > 0);

        var mana = c.CurrentMana;
        sim.SetTarget(1, sim.MonstersOnFace(0)[0]);
        TickFor(sim, 6f, 0.05f);
        Assert.Equal(mana, c.CurrentMana);
    }

    // ── Lib's fight rules in real time ────────────────────────────────────────

    /// <summary>A Random whose rolls always return the given value.</summary>
    private sealed class FixedRandom(float value) : Random
    {
        public override float  NextSingle() => value;
        public override double NextDouble() => value;
    }

    private static Skill SkillWith(string effectId, string target = SkillTarget.SingleEnemy, float scaling = 0.1f)
        => new()
        {
            Id = "fx_" + effectId, Target = target, ManaCost = 0, Damage = scaling * 100f,
            Type = SkillType.Physical, StatToScaleFrom = "ATK",
            Effects = [new SkillEffectEntry { EffectId = effectId }],
        };

    [Fact]
    public void Monsters_RollTheirAttacks_TheRoguesInstinctDodgesThem()
    {
        var sim = new WorldSim(Mesh,
            roomById: id => id == 1 ? MonsterRoom : null, canEnter: (_, _) => true,
            rng: new FixedRandom(0.999f));
        var rogue = new Character("Rogue", new Stats()) { Class = CharacterClass.Rogue };
        rogue.CurrentHealth = rogue.MaxHealth;
        sim.AddPlayer(1, rogue, new Vector2(10, 10));
        var m = sim.MonstersOnFace(0)[0];
        PlaceNextTo(sim, 1, m);

        var events = TickFor(sim, 6f);

        Assert.Contains(events, e => e is DodgedEvent d && d.Monster == m);
        Assert.DoesNotContain(events, e => e is PlayerHitEvent);
        Assert.Equal(rogue.MaxHealth, rogue.CurrentHealth);
    }

    /// <summary>The v0.3 late skills (levels 25/35/45, Lib b53bce4) come to a level-45 character of
    /// their class, and each casts in the real-time sim without failing.</summary>
    [Fact]
    public void EveryLateSkill_IsLearnedAtItsLevel_AndCasts()
    {
        var late = Myria.Lib.Core.Services.Builder.SkillFactory.All.Where(s => s.MinLevel >= 25).ToList();
        Assert.Equal(33, late.Count);
        foreach (var group in late.GroupBy(s => s.Class))
        {
            var c = new Character("Late" + group.Key, new Stats { Strength = 30, Intelligence = 30, Endurance = 10 }) { Class = group.Key, Level = 45 };
            Myria.Lib.Core.Services.Builder.SkillFactory.UpdateSkills(c);
            foreach (var skill in group)
            {
                var learned = c.Skills.SingleOrDefault(s => s.Id == skill.Id);
                Assert.True(learned != null, $"{group.Key} lacks {skill.Id} at 45");
                var sim = NewSim();
                c.CurrentHealth = c.MaxHealth / 2; c.CurrentMana = c.MaxMana;
                sim.AddPlayer(1, c, new Vector2(10, 10));
                var m = sim.MonstersOnFace(0)[0];
                m.Data.CurrentHealth = 100_000;
                PlaceNextTo(sim, 1, m);
                sim.SetTarget(1, m);
                var use = sim.UseSkill(1, learned!);
                Assert.True(use is SkillUse.Cast or SkillUse.Queued, $"{skill.Id}: {use}");
                TickFor(sim, 3f);
            }
        }
    }

    [Fact]
    public void StunSkill_PutsLibsStunOnTheMonster_ItStopsAttacking_ThenItWearsOff()
    {
        var sim = NewSim();
        var c = Knight();
        sim.AddPlayer(1, c, new Vector2(10, 10));
        var m = sim.MonstersOnFace(0)[0];
        m.Data.CurrentHealth = 100_000;
        PlaceNextTo(sim, 1, m);
        sim.SetTarget(1, m);

        Assert.Equal(SkillUse.Cast, sim.UseSkill(1, SkillWith("stun_short")));
        var cast = sim.DrainEvents();
        Assert.Contains(cast, e => e is EffectAppliedEvent { Effect.Type: EffectType.Stun } fx && fx.Monster == m);
        Assert.True(m.IsStunned);

        int turns = m.Data.ActiveEffects.Single().TurnsRemaining;
        var stunned = TickFor(sim, turns * CombatRules.CombatTurn - 0.2f);
        Assert.DoesNotContain(stunned, e => e is PlayerHitEvent h && h.Monster == m || e is DodgedEvent d && d.Monster == m);

        TickFor(sim, 0.4f);
        Assert.False(m.IsStunned);
    }

    [Fact]
    public void Poison_TicksOncePerCombatTurn_AndItsKillGoesToTheCaster()
    {
        var sim = NewSim();
        var c = Knight();
        sim.AddPlayer(1, c, new Vector2(10, 10));
        var m = sim.MonstersOnFace(0)[0];
        m.Data.CurrentHealth = 100_000;
        PlaceNextTo(sim, 1, m);
        sim.SetTarget(1, m);

        sim.UseSkill(1, SkillWith("poison_weak"));
        sim.DrainEvents();
        Assert.True(m.IsPoisoned);

        var firstTurn = TickFor(sim, CombatRules.CombatTurn + 0.05f, 0.05f);
        Assert.Single(firstTurn.OfType<MonsterDamagedEvent>(), e => e.Source == DamageSource.Poison && e.PlayerId == 1);

        m.Data.CurrentHealth = 1;
        var events = TickFor(sim, CombatRules.CombatTurn + 0.05f, 0.05f);
        var kill = Assert.Single(events.OfType<MonsterKilledEvent>());
        Assert.Equal(1, kill.PlayerId);
    }

    [Fact]
    public void Silenced_CantUseSkills_Stunned_CantActAtAll()
    {
        var sim = NewSim();
        var c = Knight();
        var p = sim.AddPlayer(1, c, new Vector2(150, 50));
        var heal = new Skill { Id = "heal", Target = SkillTarget.Self, IsHealing = true, Heal = 10f };

        c.ActiveEffects.Add(new ActiveEffect { DefinitionId = "silence_short", Type = EffectType.Silence, TurnsRemaining = 2 });
        Assert.Equal(SkillUse.Silenced, sim.UseSkill(1, heal));

        c.ActiveEffects.Clear();
        c.ActiveEffects.Add(new ActiveEffect { DefinitionId = "stun_short", Type = EffectType.Stun, TurnsRemaining = 2 });
        Assert.Equal(SkillUse.Stunned, sim.UseSkill(1, heal));
        sim.SetMoveDirection(1, new Vector2(1, 0));
        sim.Tick(0.5f);
        Assert.Equal(150, p.Position.X, 3);                 // can't move either

        TickFor(sim, 2 * CombatRules.CombatTurn + 0.2f);    // two turns later it wore off
        Assert.Empty(c.ActiveEffects);
        Assert.True(p.Position.X > 150);
    }

    [Fact]
    public void Lifesteal_HealsOncePerCast_FromAllTheDamageAnAreaSkillDealt()
    {
        var sim = NewSim();
        var c = Knight();
        sim.AddPlayer(1, c, new Vector2(10, 10));
        var monsters = sim.MonstersOnFace(0);
        foreach (var mon in monsters) { mon.Position = new Vector2(10, 10); mon.Data.CurrentHealth = 100_000; }
        sim.Teleport(1, new Vector2(11, 10));
        c.CurrentHealth = 1;

        sim.UseSkill(1, SkillWith("lifesteal_soul", SkillTarget.AllEnemies, scaling: 2f));
        var events = sim.DrainEvents();

        var area = Assert.Single(events.OfType<AreaHitEvent>());
        Assert.Equal(monsters.Count, area.Hits);
        var healed = Assert.Single(events.OfType<HealedEvent>());
        Assert.Equal(1 + healed.Amount, c.CurrentHealth);
        Assert.DoesNotContain(events, e => e is EffectAppliedEvent);   // instant, never applied to a monster
    }

    // ── Death ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Dying_HappensOnce_EvenIfSeveralMonstersHitTheSameTick()
    {
        var sim = NewSim();
        var c = Knight();
        sim.AddPlayer(1, c, new Vector2(10, 10));
        var monsters = sim.MonstersOnFace(0);
        Assert.True(monsters.Count >= 2);
        // Everyone on top of the player, ready to swing.
        foreach (var mon in monsters) mon.Position = new Vector2(10, 10);
        sim.Teleport(1, new Vector2(10.5f, 10));
        c.CurrentHealth = 1;
        long xpBefore = c.Experience = 1000;

        var events = TickFor(sim, 4f);

        Assert.Single(events.OfType<PlayerDiedEvent>());
        Assert.True(sim.GetPlayer(1)!.IsDead);
        long expectedPenalty = Math.Min((long)(c.ExpForNextLvl * 0.01f), xpBefore);
        Assert.Equal(xpBefore - expectedPenalty, c.Experience);
    }

    [Fact]
    public void Respawn_RestoresHpAndMana_AndMonstersForgetThePlayer()
    {
        var sim = NewSim();
        var c = Knight();
        var p = sim.AddPlayer(1, c, new Vector2(10, 10));
        var m = sim.MonstersOnFace(0)[0];
        PlaceNextTo(sim, 1, m);
        TickFor(sim, 0.3f);
        Assert.Equal(MonsterAiState.Aggroed, m.State);

        c.CurrentHealth = 1; c.CurrentMana = 0;
        sim.Respawn(1, new Vector2(150, 50));

        Assert.False(p.IsDead);
        Assert.Equal(c.MaxHealth, c.CurrentHealth);
        Assert.Equal(c.MaxMana, c.CurrentMana);
        Assert.Equal(1, p.Face);
        Assert.Equal(MonsterAiState.Idle, m.State);
    }

    // ── Several players (why option A) ────────────────────────────────────────

    [Fact]
    public void TwoPlayers_SeeTheSameMonsters_AndTheKillPaysBoth()
    {
        var sim = NewSim();
        var a = sim.AddPlayer(1, Knight("A"), new Vector2(10, 10));
        var b = sim.AddPlayer(2, Knight("B"), new Vector2(12, 10));
        var m = sim.MonstersOnFace(a.Face)[0];
        Assert.Same(m, sim.MonstersOnFace(b.Face)[0]);   // one shared monster, not a copy each

        PlaceNextTo(sim, 1, m);
        sim.Teleport(2, m.Position + new Vector2(-1f, 0f));
        sim.SetTarget(1, m); sim.SetTarget(2, m);
        m.Data.CurrentHealth = m.Data.MaxHealth;

        sim.StartAutoAttack(1);
        sim.StartAutoAttack(2);
        var events = TickFor(sim, 30f);

        var damagers = events.OfType<MonsterDamagedEvent>().Where(e => e.Monster == m).Select(e => e.PlayerId).Distinct();
        Assert.Equal([1, 2], damagers.OrderBy(x => x));            // both hit the same monster
        var kills = events.OfType<MonsterKilledEvent>().Where(e => e.Monster == m).ToList();
        Assert.Equal([1, 2], kills.Select(k => k.PlayerId).OrderBy(x => x));   // P3: both fought it, both are paid
        Assert.All(kills, k => Assert.Equal(m.Data.Exp, k.Reward.Xp));         // full XP each, as in Lib
        Assert.Null(a.Target); Assert.Null(b.Target);              // both drop the dead monster
    }

    // ── Ground loot and the map (P4) ──────────────────────────────────────────

    private static void FillBags(Character c)
    {
        c.Inventory.Items.Clear();
        for (int i = 0; i < c.Inventory.Capacity; i++)
            c.Inventory.Items.Add(new MaterialItem { Id = $"filler_{i}", Name = $"Filler {i}" });
    }

    /// <summary>A alone beside a monster that drops two ore and dies to one hit.</summary>
    private (WorldSim Sim, SimPlayer P, SimMonster M) OreMonster()
    {
        var sim = NewSim();
        var p = sim.AddPlayer(1, Knight("Solo"), new Vector2(10, 10));
        var m = sim.MonstersOnFace(0)[0];
        m.Data.LootTable = [new MaterialItem { Id = "ore", Name = "Ore", StackSize = 2 }];
        m.Data.CurrentHealth = 1;
        PlaceNextTo(sim, 1, m);
        return (sim, p, m);
    }

    private static List<SimEvent> KillWith(WorldSim sim, int playerId, SimMonster m)
    {
        sim.SetTarget(playerId, m);
        sim.StartAutoAttack(playerId);
        return TickFor(sim, 5f).ToList();
    }

    [Fact]
    public void Kill_DropsTheLootOnTheGround_ForTheKillerOnly_PickedUpWithinReach_OnceThereIsRoom()
    {
        var (sim, p, m) = OreMonster();
        var other = sim.AddPlayer(2, Knight("Other"), new Vector2(12, 10));
        var killedAt = m.Position;
        var kill = Assert.Single(KillWith(sim, 1, m).OfType<MonsterKilledEvent>());
        Assert.Equal(new LootLine("Ore", 2), Assert.Single(kill.Loot));
        Assert.DoesNotContain(p.Character.Inventory.Items, i => i.Id == "ore");   // not straight into the bags

        var drop = Assert.Single(sim.DropsOf(1));
        Assert.Equal(killedAt, drop.Position);
        Assert.Empty(sim.DropsOf(2));                                   // a stranger doesn't see it
        sim.Teleport(2, killedAt);
        Assert.False(sim.PickUpLoot(2).Nearby);

        sim.Teleport(1, killedAt + new Vector2(WorldSim.PickupRange + 1f, 0f));
        Assert.False(sim.IsNearLoot(1));
        Assert.False(sim.PickUpLoot(1).Nearby);                         // too far

        sim.Teleport(1, killedAt + new Vector2(1f, 0f));
        FillBags(p.Character);
        Assert.True(sim.IsNearLoot(1));
        var stillFull = sim.PickUpLoot(1);
        Assert.True(stillFull.Nearby && stillFull.Full);
        Assert.Empty(stillFull.PickedUp);
        Assert.Single(sim.DropsOf(1));                                  // stays on the ground

        p.Character.Inventory.Items.RemoveAt(0);
        var picked = sim.PickUpLoot(1);
        Assert.False(picked.Full);
        Assert.Equal(new LootLine("Ore", 2), Assert.Single(picked.PickedUp));
        Assert.Contains(p.Character.Inventory.Items, i => i.Id == "ore" && i.StackSize == 2);
        Assert.Empty(sim.DropsOf(1));
    }

    [Fact]
    public void Drops_VanishAfterAWhile_OrWhenNobodyWhoMayTakeThemIsLeft()
    {
        var (sim, _, m) = OreMonster();
        KillWith(sim, 1, m);
        Assert.Single(sim.DropsOf(1));
        TickFor(sim, WorldSim.DropLifetime, 1f);
        Assert.Empty(sim.DropsOf(1));

        var (sim2, _, m2) = OreMonster();
        KillWith(sim2, 1, m2);
        sim2.RemovePlayer(1);
        sim2.AddPlayer(1, Knight("Solo"), new Vector2(10, 10));         // back again: it's gone
        Assert.Empty(sim2.DropsOf(1));
    }

    [Fact]
    public void TheLoot_GoesToWhoeverDealtTheMostDamage_NotTheKiller_ButXpToEveryone()
    {
        var (sim, a, m) = OreMonster();
        var b = sim.AddPlayer(2, Knight("B"), m.Position + new Vector2(-1f, 0f));
        m.AddThreat(2, 1f);
        m.AddDamage(2, 500);                                            // B wore it down; A lands the last hit
        var kills = KillWith(sim, 1, m).OfType<MonsterKilledEvent>().ToList();

        Assert.Single(sim.DropsOf(2));
        Assert.Empty(sim.DropsOf(1));
        Assert.Empty(kills.Single(k => k.PlayerId == 1).Loot);
        Assert.Equal(new LootLine("Ore", 2), Assert.Single(kills.Single(k => k.PlayerId == 2).Loot));
        Assert.All(kills, k => Assert.Equal(m.Data.Exp, k.Reward.Xp));
    }

    [Fact]
    public void APartysDamage_AddsUp_AndEveryMemberMayPickUp_WithoutALootMaster()
    {
        var (sim, a, m) = OreMonster();
        var c = sim.AddPlayer(3, Knight("C"), m.Position + new Vector2(0f, 1f));
        var b = sim.AddPlayer(2, Knight("B"), m.Position + new Vector2(-1f, 0f));   // a stranger
        foreach (int id in new[] { 1, 3 }) sim.SetParty(id, 7);
        m.AddThreat(2, 1f); m.AddThreat(3, 1f);
        m.AddDamage(2, 300);                                            // more than either member alone,
        m.AddDamage(1, 200); m.AddDamage(3, 200);                       // less than both together
        KillWith(sim, 1, m);

        Assert.Single(sim.DropsOf(1));
        Assert.Single(sim.DropsOf(3));
        Assert.Empty(sim.DropsOf(2));
        sim.Teleport(3, m.Position);
        Assert.Equal(new LootLine("Ore", 2), Assert.Single(sim.PickUpLoot(3).PickedUp));
        Assert.Empty(sim.DropsOf(1));                                   // one drop, picked up once
    }

    [Fact]
    public void VisitedFaces_AreRecorded_AsThePlayerWalks_AndRestored()
    {
        var sim = NewSim();
        var p = sim.AddPlayer(1, Knight(), new Vector2(150, 50), visitedFaces: [2, 999, -1]);
        Assert.Equal([1, 2], p.VisitedFaces.Order());                   // where it stands, plus the saved one; junk dropped
        sim.SetMoveDirection(1, new Vector2(-1, 0));
        TickFor(sim, 8f);
        Assert.Equal(0, p.Face);
        Assert.Equal([0, 1, 2], p.VisitedFaces.Order());
    }

    // ── Group rules (P3) ──────────────────────────────────────────────────────

    /// <summary>Ticks the world while topping the monster's health up: a fight that doesn't end.</summary>
    private static void KeepFighting(WorldSim sim, SimMonster m, float seconds)
    {
        for (float t = 0; t < seconds; t += 0.1f)
        {
            m.Data.CurrentHealth = m.Data.MaxHealth;
            sim.Tick(0.1f);
            sim.DrainEvents();
        }
    }

    /// <summary>Two players beside one monster on face 0.</summary>
    private (WorldSim Sim, SimPlayer A, SimPlayer B, SimMonster M) Duo()
    {
        var sim = NewSim();
        var a = sim.AddPlayer(1, Knight("A"), new Vector2(10, 10));
        var b = sim.AddPlayer(2, Knight("B"), new Vector2(12, 10));
        var m = sim.MonstersOnFace(0)[0];
        PlaceNextTo(sim, 1, m);
        sim.Teleport(2, m.Position + new Vector2(-1f, 0f));
        return (sim, a, b, m);
    }

    [Fact]
    public void AnXpBonus_AddsItsShareOfTheMonstersXp()
    {
        var (sim, a, _, m) = Duo();
        a.XpBonus = 0.07;
        m.Data.CurrentHealth = 1;
        var kill = KillWith(sim, 1, m).OfType<MonsterKilledEvent>().Single(e => e.PlayerId == 1);
        long expected = m.Data.Exp + (long)(m.Data.Exp * 0.07);
        Assert.Equal(expected, kill.Reward.Xp);
    }

    [Fact]
    public void Kill_PaysOnlyThoseWhoFought_NotWhoeverStoodBy()
    {
        var (sim, a, b, m) = Duo();
        sim.SetTarget(1, m);
        sim.StartAutoAttack(1);
        var events = TickFor(sim, 30f);

        var kill = Assert.Single(events.OfType<MonsterKilledEvent>(), e => e.Monster == m);
        Assert.Equal(1, kill.PlayerId);        // B stood next to it but never attacked
        Assert.Equal(0, b.Character.Experience);
    }

    [Fact]
    public void Kill_AFallenFighter_GetsQuestCreditOnly_AndSomeoneWhoLeftTheFace_Nothing()
    {
        var (sim, a, b, m) = Duo();
        var c = sim.AddPlayer(3, Knight("C"), m.Position + new Vector2(0f, 1f));
        m.AddThreat(2, 1f);                    // B fought it, then fell
        m.AddThreat(3, 1f);                    // C fought it, then walked off to another face
        b.IsDead = true;                       // fell in the fight
        sim.Teleport(3, new Vector2(150, 50));
        sim.DrainEvents();

        m.Data.CurrentHealth = 1;
        sim.SetTarget(1, m);
        sim.StartAutoAttack(1);
        var events = TickFor(sim, 20f);

        var kills = events.OfType<MonsterKilledEvent>().Where(e => e.Monster == m).ToList();
        Assert.Equal([1, 2], kills.Select(k => k.PlayerId).OrderBy(x => x));
        var fallen = kills.Single(k => k.PlayerId == 2).Reward;
        Assert.Equal(0, fallen.Xp);
        Assert.True(kills.Single(k => k.PlayerId == 1).Reward.Xp > 0);
        Assert.Equal(0, c.Character.Experience);
    }

    [Fact]
    public void ATauntingSkill_PullsTheMonsterOffTheDamageDealer()
    {
        var (sim, a, b, m) = Duo();
        sim.SetTarget(2, m);
        sim.StartAutoAttack(2);
        KeepFighting(sim, m, 3f);
        Assert.Equal(2, m.TargetId);           // B started it

        var taunt = new Skill { Id = "taunt_test", Name = "Taunt", Target = SkillTarget.SingleEnemy, AggroModifier = 10f };
        sim.SetTarget(1, m);
        Assert.Equal(SkillUse.Cast, sim.UseSkill(1, taunt));
        KeepFighting(sim, m, 0.2f);
        Assert.Equal(1, m.TargetId);
    }

    [Fact]
    public void OnePlayerRespawning_DoesntCalmAMonsterFightingSomeoneElse()
    {
        var (sim, a, b, m) = Duo();
        sim.SetTarget(1, m);
        sim.StartAutoAttack(1);
        KeepFighting(sim, m, 2f);
        Assert.Equal(1, m.TargetId);

        b.IsDead = true;                       // fell in the fight
        sim.Respawn(2, new Vector2(150, 50));
        Assert.Equal((MonsterAiState.Aggroed, (int?)1), (m.State, m.TargetId));
    }

    [Fact]
    public void PartyMembersOnTheFace_ShareTheKill_EvenWithoutHittingIt_OthersDont()
    {
        var (sim, a, b, m) = Duo();
        var away = sim.AddPlayer(3, Knight("Away"), new Vector2(150, 50));   // in the party, other face
        var stranger = sim.AddPlayer(4, Knight("Stranger"), m.Position + new Vector2(0f, 2f));
        foreach (int id in new[] { 1, 2, 3 }) sim.SetParty(id, 7);
        m.Data.CurrentHealth = 1;
        sim.SetTarget(1, m);
        sim.StartAutoAttack(1);
        var events = TickFor(sim, 20f);

        var paid = events.OfType<MonsterKilledEvent>().Where(e => e.Monster == m).Select(e => e.PlayerId).OrderBy(x => x);
        Assert.Equal([1, 2], paid);            // B never swung but is in A's party, on the face
        Assert.Equal(0, away.Character.Experience);
        Assert.Equal(0, stranger.Character.Experience);
    }

    /// <summary>A and B in party 7 with A as loot master, beside a monster that drops one ore.</summary>
    private (WorldSim Sim, SimPlayer A, SimPlayer B, SimMonster M) LootParty()
    {
        var (sim, a, b, m) = Duo();
        foreach (int id in new[] { 1, 2 }) { sim.SetParty(id, 7); sim.SetLootMaster(id, 1); }
        m.Data.LootTable = [new MaterialItem { Id = "ore", Name = "Ore" }];
        m.Data.CurrentHealth = 1;
        return (sim, a, b, m);
    }

    [Fact]
    public void ALootMaster_IsTheOnlyMemberWhoMayPickUpThePartysLoot()
    {
        var (sim, a, b, m) = LootParty();
        var kills = KillWith(sim, 2, m).OfType<MonsterKilledEvent>().ToList();   // B kills it

        var bKill = kills.Single(e => e.PlayerId == 2);
        Assert.Equal("A", bKill.LootMaster);
        Assert.Empty(bKill.Loot);
        Assert.Equal(m.Data.Exp, bKill.Reward.Xp);                      // XP stays B's
        Assert.Single(kills.Single(e => e.PlayerId == 1).Loot);
        Assert.Empty(sim.DropsOf(2));
        Assert.False(sim.PickUpLoot(2).Nearby);
        Assert.Single(sim.PickUpLoot(1).PickedUp);
    }

    [Fact]
    public void ClearingTheLootMaster_LetsEveryMemberPickUp_AndLeavingThePartyLosesTheClaim()
    {
        var (sim, a, b, m) = LootParty();
        KillWith(sim, 2, m);
        foreach (int id in new[] { 1, 2 }) sim.SetLootMaster(id, null);
        Assert.Single(sim.DropsOf(2));

        var c = sim.AddPlayer(3, Knight("C"), m.Position);              // joins after the kill: not theirs
        sim.SetParty(3, 7);
        Assert.Empty(sim.DropsOf(3));

        sim.SetParty(2, null);                                          // B leaves the party
        Assert.Null(b.LootMasterId);
        Assert.Empty(sim.DropsOf(2));
        Assert.Single(sim.DropsOf(1));
    }

    [Fact]
    public void AGroupHeal_ReachesPartyMembersNearby_NotStrangersOrFarOnes()
    {
        var sim = NewSim();
        var healer   = sim.AddPlayer(1, Knight("Healer"), new Vector2(150, 50));
        var friend   = sim.AddPlayer(2, Knight("Friend"), new Vector2(153, 50));
        var farFriend = sim.AddPlayer(3, Knight("Far"), new Vector2(150 + CombatRules.AoeRadius + 5, 50));
        var stranger = sim.AddPlayer(4, Knight("Stranger"), new Vector2(151, 50));
        foreach (int id in new[] { 1, 2, 3 }) sim.SetParty(id, 9);
        foreach (var p in new[] { healer, friend, farFriend, stranger }) p.Character.CurrentHealth = 10;

        var prayer = new Skill { Id = "group_heal_test", Name = "Prayer", Target = SkillTarget.AllAllies, IsHealing = true, Heal = 10f };
        Assert.Equal(SkillUse.Cast, sim.UseSkill(1, prayer));

        Assert.True(healer.Character.CurrentHealth > 10);
        Assert.True(friend.Character.CurrentHealth > 10);
        Assert.Equal(10, farFriend.Character.CurrentHealth);
        Assert.Equal(10, stranger.Character.CurrentHealth);
        Assert.Contains(sim.DrainEvents(), e => e is HealedEvent { PlayerId: 2 });   // the friend sees it
    }

    [Fact]
    public void LeavingTheWorld_ForfeitsThreat_AndTheMonsterTurnsOnWhoeverIsLeft()
    {
        var (sim, a, b, m) = Duo();
        m.AddThreat(1, 5f);
        m.AddThreat(2, 1f);
        KeepFighting(sim, m, 0.2f);
        Assert.Equal(1, m.TargetId);

        sim.RemovePlayer(1);
        Assert.False(m.Threat.ContainsKey(1));
        KeepFighting(sim, m, 0.2f);
        Assert.Equal(2, m.TargetId);
    }

    [Fact]
    public void Monster_ChasesTheNearerOfTwoPlayers()
    {
        var sim = NewSim();
        var m = sim.MonstersOnFace(0)[0];
        sim.AddPlayer(1, Knight("Far"),  m.Position + new Vector2(8f, 0f));
        sim.AddPlayer(2, Knight("Near"), m.Position + new Vector2(0f, 3f));
        sim.Tick(0.1f);
        Assert.Equal(2, m.TargetId);
    }
    // ── Neighbouring rooms ────────────────────────────────────────────────────

    [Fact]
    public void TheRoomsNextToThePlayer_AreLoadedAndAlive()
    {
        var sim = NewSim();
        var p = sim.AddPlayer(1, Knight(), new Vector2(150, 50));       // face 1, between faces 0 and 2
        Assert.Equal([0, 1, 2], sim.ActiveFaces().Order());

        // A monster killed next door respawns while the player stands in the room beside it.
        var m = sim.MonstersOnFace(0)[0];
        m.Data.CurrentHealth = 0;
        TickFor(sim, 1f);
        Assert.True(m.IsRespawning);
        TickFor(sim, 61f, step: 0.5f);
        Assert.True(m.IsAlive);
    }

    [Fact]
    public void TheSnapshot_CarriesTheNeighbouringRoomsMonsters_WithTheirFace()
    {
        var sim = NewSim();
        var p = sim.AddPlayer(1, Knight(), new Vector2(150, 50));
        var snap = WorldMessages.Snapshot(sim, p, tick: 1, timeOfDay: 0f, lastInputSeq: 0);
        Assert.Contains(snap.Monsters, m => m.Face == 0);
        Assert.Contains(snap.Monsters, m => m.Face == 2);
        Assert.Equal(sim.MonstersOnFace(0).Count + sim.MonstersOnFace(2).Count, snap.Monsters.Count);
    }

    [Fact]
    public void AMonsterInTheNextRoom_IsWalkedTo_NotHitFromAcrossTheBorder()
    {
        var sim = NewSim();
        var c = Knight();
        var p = sim.AddPlayer(1, c, new Vector2(100.6f, 50));          // face 1, right at the border
        var m = sim.MonstersOnFace(0)[0];
        m.Position = new Vector2(99.6f, 50);                             // face 0, a step away
        int hp = m.Data.CurrentHealth;

        sim.SetTarget(1, m);
        sim.StartAutoAttack(1);
        sim.Tick(0.05f);
        Assert.Equal(hp, m.Data.CurrentHealth);                         // not from the other room
        Assert.True(p.Position.X < 100.6f);                              // walking over instead

        var events = TickFor(sim, 3f);
        Assert.Equal(0, p.Face);
        Assert.True(m.Data.CurrentHealth < hp || events.OfType<MissedEvent>().Any() || events.OfType<DodgedEvent>().Any());
    }
}
