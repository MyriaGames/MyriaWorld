using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Monsters;
using Myria.Lib.Core.Entities.Skills;
using Myria.Lib.Core.Services.Manager;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Lib.Combat;
using Myria.Mono.Lib.Monsters;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// Real-time combat rules and kill rewards in Myria.Mono.Lib (P0, option A). The client offline and the
/// Mono realm compute fights with these, so they're pinned with a fixed random source.
/// </summary>
[Collection("GameData")]
public class CombatRulesTests
{
    /// <summary>A Random whose rolls always return the given value.</summary>
    private sealed class FixedRandom(float value) : Random
    {
        public override float  NextSingle() => value;
        public override double NextDouble() => value;
    }

    private static Character Knight(int level = 1)
    {
        var c = new Character("RulesTest", new Stats { Strength = 20, Dexterity = 5 }) { Class = CharacterClass.Knight };
        c.Level = level;
        return c;
    }

    private static Monster Dummy(int level = 1, int dex = 0) =>
        new(1, "Dummy", new Stats { Strength = 5, Dexterity = dex }, "", 10) { Level = level };

    // ── Misses ────────────────────────────────────────────────────────────────

    [Fact]
    public void Miss_BaseChanceIsFivePercent()
    {
        Assert.True(CombatRules.RollMiss(Knight(), Dummy(), new FixedRandom(0.049f)));
        Assert.False(CombatRules.RollMiss(Knight(), Dummy(), new FixedRandom(0.051f)));
    }

    [Fact]
    public void Miss_GrowsWithTheTargetsLevelLead_CappedAtFortyPercent()
    {
        // 3 levels above: 5% + 9% = 14%
        Assert.True(CombatRules.RollMiss(Knight(1), Dummy(level: 4), new FixedRandom(0.13f)));
        Assert.False(CombatRules.RollMiss(Knight(1), Dummy(level: 4), new FixedRandom(0.15f)));
        // 50 levels above would be 155%, capped at 40%
        Assert.False(CombatRules.RollMiss(Knight(1), Dummy(level: 51), new FixedRandom(0.41f)));
    }

    // ── Damage ────────────────────────────────────────────────────────────────

    [Fact]
    public void AutoAttack_CritMultipliesTheNormalHit()
    {
        var k = Knight(); var m = Dummy();
        var (normal, crit1) = CombatRules.AutoAttackDamage(k, m, new FixedRandom(0.9f));
        var (critDmg, crit2) = CombatRules.AutoAttackDamage(k, m, new FixedRandom(0.1f));

        Assert.False(crit1);
        Assert.True(crit2);
        Assert.Equal((int)(normal * CombatRules.CritMultiplier), critDmg);
        int atk = k.TotalPhysicalAttack;
        Assert.Equal(Math.Max(atk / 5, atk - m.DefandPhysical()) + k.Level * 5, normal);
    }

    [Fact]
    public void Damage_IsAlwaysAtLeastOne()
    {
        var weak = new Skill { Type = SkillType.Physical, ScalingFactor = 0f };
        Assert.Equal(1, CombatRules.SkillDamage(Knight(), weak, Dummy()));
        Assert.Equal(1, CombatRules.MonsterHitDamage(0, Knight()));
        Assert.True(CombatRules.ManaRegenAmount(Knight()) >= 1);
    }

    // ── Reach ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Reach_ComesFromTheClass_AndASkillCanOverrideIt()
    {
        var archer = new Character("A", new Stats()) { Class = CharacterClass.Archer };
        Assert.Equal(10f, CombatRules.AttackRange(archer));                    // classes.json
        Assert.Equal(CombatRules.DefaultMeleeRange,
            CombatRules.AttackRange(new Character("X", new Stats()) { Class = "NoSuchClass" }));

        Assert.Equal(10f, CombatRules.SkillRange(new Skill { Range = 0f }, archer));
        Assert.Equal(3f,  CombatRules.SkillRange(new Skill { Range = 3f }, archer));
    }

    // ── Status effects ────────────────────────────────────────────────────────

    [Fact]
    public void MagicalSkill_CanPoison_ButNotTwice()
    {
        var m = new SimMonster(Dummy(), new(0, 0), 0);
        var magic = new Skill { Type = SkillType.Magical };

        Assert.Equal(StatusEffect.Poisoned, CombatRules.TryApplyStatus(Knight(), magic, m, new FixedRandom(0.1f)));
        Assert.Equal(CombatRules.PoisonDuration, m.PoisonTimer);
        Assert.Equal(StatusEffect.None, CombatRules.TryApplyStatus(Knight(), magic, m, new FixedRandom(0.1f)));
    }

    [Fact]
    public void PhysicalSkill_CanStun_AboveTheChanceItDoesNot()
    {
        var m = new SimMonster(Dummy(), new(0, 0), 0);
        var phys = new Skill { Type = SkillType.Physical };

        Assert.Equal(StatusEffect.None, CombatRules.TryApplyStatus(Knight(), phys, m, new FixedRandom(0.5f)));
        Assert.Equal(StatusEffect.Stunned, CombatRules.TryApplyStatus(Knight(), phys, m, new FixedRandom(0.05f)));
        Assert.Equal(CombatRules.StunDuration, m.StunTimer);
    }

    // ── Kill rewards ──────────────────────────────────────────────────────────

    [Fact]
    public void Kill_GrantsXp_AndCountsTowardKillQuests()
    {
        var c = Knight();
        var quest = QuestManager.StartQuest(c,
            QuestManager.GetAvailableForCharacter(c).First(q => q.RequiredKills.Count > 0 && !q.IsDynamic && q.RequiredRoomId == null));
        int monsterId = quest.RequiredKills.Keys.First();
        long xpBefore = c.Experience + c.Level * 1_000_000L;

        var reward = KillRewards.Grant(c, new Monster(monsterId, "Target", new Stats(), "", 25), roomId: null);

        Assert.Equal(25, reward.Xp);
        Assert.True(c.Experience + c.Level * 1_000_000L > xpBefore); // XP (or a level-up) happened
        Assert.Equal(1, quest.KillProgress[monsterId]);
    }

    [Fact]
    public void Kill_ReportsTheQuestItCompletes_AndStopsCountingPastTheGoal()
    {
        var c = Knight();
        var quest = QuestManager.StartQuest(c,
            QuestManager.GetAvailableForCharacter(c).First(q =>
                q.RequiredKills.Count == 1 && q.RequiredItems.Count == 0 && !q.IsDynamic && q.RequiredRoomId == null));
        var (monsterId, required) = quest.RequiredKills.First();
        var monster = new Monster(monsterId, "Target", new Stats(), "", 1);

        KillReward last = null!;
        for (int i = 0; i < required; i++) last = KillRewards.Grant(c, monster, null);
        Assert.Contains(quest, last.QuestsCompleted);
        Assert.Equal(QuestStatus.Completed, quest.Status);

        KillRewards.Grant(c, monster, null);
        Assert.Equal(required, quest.KillProgress[monsterId]); // capped (Lib rule; Mono's old copy kept counting)
    }

    [Fact]
    public void Kill_SetsTheCharactersRoom()
    {
        var c = Knight();
        KillRewards.Grant(c, Dummy(), roomId: 7);
        Assert.Equal(7, c.CurrentRoomId);
    }
}
