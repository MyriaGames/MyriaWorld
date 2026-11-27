using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Effects;
using Myria.Lib.Core.Entities.Monsters;
using Myria.Lib.Core.Entities.Skills;
using Myria.Lib.Core.Services.Manager;
using Myria.Lib.Core.Systems;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Lib.Combat;
using Myria.Mono.Lib.Monsters;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// Real-time combat rules (Lib's fight system in real time) and kill rewards in Myria.Mono.Lib. The client offline and the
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

    // ── Hit and dodge (Lib's CombatSystem.HitChance) ──────────────────────────

    [Fact]
    public void AutoAttack_AimAtOrAboveEvasion_AlwaysHits()
    {
        var k = Knight(); var m = Dummy(dex: 0);
        Assert.True(k.TotalAim >= m.TotalEvasion);
        Assert.True(CombatRules.AutoAttack(k, m, new FixedRandom(0.999f)).Damage > 0);
    }

    [Fact]
    public void AutoAttack_BelowEvasion_HitsWithAimOverEvasion()
    {
        var k = Knight(); var m = Dummy(dex: 200);
        float chance = CombatSystem.HitChance(k.TotalAim, m.TotalEvasion, m.InstinctDodge);
        Assert.InRange(chance, 0.01f, 0.99f);

        Assert.True(CombatRules.AutoAttack(k, m, new FixedRandom(chance - 0.01f)).Damage > 0);
        Assert.Equal(0, CombatRules.AutoAttack(k, m, new FixedRandom(chance + 0.01f)).Damage);   // missed
    }

    [Fact]
    public void MonsterAttack_TheRogueKeepsItsInstinctDodge_TheKnightDoesNot()
    {
        var monster = Dummy(level: 5, dex: 50);
        var rogue   = new Character("R", new Stats()) { Class = CharacterClass.Rogue };
        var knight  = new Character("K", new Stats()) { Class = CharacterClass.Knight };
        Assert.True(rogue.InstinctDodge > 0f);
        Assert.Equal(0f, knight.InstinctDodge);
        Assert.True(monster.TotalAim >= rogue.TotalEvasion && monster.TotalAim >= knight.TotalEvasion);

        // A roll near 1: without Instinct an aim >= evasion attack always lands, with it it's dodged.
        Assert.True(CombatRules.MonsterAttack(monster, knight, new FixedRandom(0.999f)) > 0);
        Assert.Equal(0, CombatRules.MonsterAttack(monster, rogue, new FixedRandom(0.999f)));
    }

    // ── Damage (Lib's rules) ──────────────────────────────────────────────────

    [Fact]
    public void AutoAttack_CanCrit_AndACritHitsHarder()
    {
        var k = Knight(); var m = Dummy();
        var (normal, crit1) = CombatRules.AutoAttack(k, m, new FixedRandom(0.9f));   // above any crit chance
        var (critDmg, crit2) = CombatRules.AutoAttack(k, m, new FixedRandom(0.0f));  // below it

        Assert.False(crit1);
        Assert.True(crit2);
        Assert.True(critDmg > normal);
    }

    [Fact]
    public void Skills_UseLibsDamageAndHealRules_AtLeastOne()
    {
        var k = Knight(); var m = Dummy();
        var strike = new Skill { Type = SkillType.Physical, ScalingFactor = 1.5f, StatToScaleFrom = "ATK" };
        Assert.Equal(CombatSystem.SkillDamage(k, strike, m), CombatRules.SkillDamage(k, strike, m));

        var weak = new Skill { Type = SkillType.Physical, ScalingFactor = 0f };
        Assert.Equal(1, CombatRules.SkillDamage(k, weak, m));

        var heal = new Skill { IsHealing = true, ScalingFactor = 1f, StatToScaleFrom = "SPR" };
        Assert.Equal(CombatSystem.SkillHeal(k, heal), CombatRules.HealAmount(k, heal));
        Assert.True(CombatRules.ManaRegenAmount(k) >= 1);
    }

    [Fact]
    public void SkillCooldown_IsTheLibCooldownInTurns_AtLeastTheGlobalCooldown()
    {
        Assert.Equal(CombatRules.GlobalCooldown, CombatRules.SkillCooldown(new Skill { Cooldown = 0 }));
        Assert.Equal(3 * CombatRules.CombatTurn, CombatRules.SkillCooldown(new Skill { Cooldown = 3 }));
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

    // ── Effects (Lib's data-driven skill effects) ─────────────────────────────

    [Fact]
    public void CreateEffects_BuildsTheSkillsLibEffects_FromEffectsJson()
    {
        var skill = new Skill
        {
            Id = "test", ScalingFactor = 1f, StatToScaleFrom = "ATK",
            Effects =
            [
                new SkillEffectEntry { EffectId = "stun_short" },
                new SkillEffectEntry { EffectId = "def_buff_minor", ApplyTo = EffectTarget.Caster },
                new SkillEffectEntry { EffectId = "no_such_effect" },
            ],
        };

        var effects = CombatRules.CreateEffects(Knight(), skill).ToList();

        Assert.Equal(2, effects.Count);                                       // unknown id skipped
        Assert.Equal(EffectType.Stun, effects[0].Effect.Type);
        Assert.True(effects[0].Effect.TurnsRemaining > 0);
        Assert.Equal(EffectTarget.Caster, effects[1].Entry.ApplyTo);
        Assert.All(effects, e => Assert.Equal("RulesTest", e.Effect.SourceCharacterName));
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
