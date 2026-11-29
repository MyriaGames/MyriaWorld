using System.Numerics;
using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Monsters;
using Myria.Lib.Core.Entities.Skills;
using Myria.Lib.Core.Services.Builder;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Lib.Combat;
using Myria.Mono.Lib.Monsters;
using Myria.Mono.Lib.Navigation;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>RT2/RT3: Mono's per-skill ranges and ranged monsters (Content/combat_ranges.json).</summary>
[Collection("GameData")]
public class CombatRangesTests
{
    private static readonly NavMesh Flat = new(
        [new(0, 0), new(100, 0), new(100, 100), new(0, 100)],
        [new NavFace { VertexIndices = [0, 1, 2, 3] }]);

    private static Character Of(string cls) => new("Ranger", new Stats()) { Class = cls };

    [Fact]
    public void ASkillsReach_IsLibsRange_ThenMonosFile_ThenTheClassReach()
    {
        var mage = Of(CharacterClass.ElementalMage);
        Assert.Equal(10f, CombatRules.SkillRange(new Skill { Id = "frost_shard" }, mage));   // the file
        Assert.Equal(6f, CombatRules.SkillRange(new Skill { Id = "spark" }, mage));
        Assert.Equal(8f, CombatRules.SkillRange(new Skill { Id = "flame_bolt" }, mage));     // the class
        Assert.Equal(2.4f, CombatRules.SkillRange(new Skill { Id = "feral_slash" }, Of(CharacterClass.Hunter)));   // melee on a ranged class
        Assert.Equal(8f, CombatRules.SkillRange(new Skill { Id = "smite" }, Of(CharacterClass.Cleric)));          // a spell on a melee class
        Assert.Equal(15f, CombatRules.SkillRange(new Skill { Id = "frost_shard", Range = 15f }, mage));          // Lib's own wins
    }

    [Fact]
    public void TheFile_NamesOnlyRealSkillsAndMonsters()
    {
        foreach (var id in new[] { "crippling_shot", "mark_prey", "challenge", "holy_light", "spark", "void_spike", "nature_bolt", "shadow_veil" })
        {
            Assert.NotNull(SkillFactory.GetSkill(id));
            Assert.NotNull(CombatRanges.Skill(id));
        }
        foreach (int id in new[] { 7, 11, 13, 22, 25, 32, 42, 47, 51 })
        {
            Assert.NotNull(Myria.Lib.Core.Services.MonsterService.GetMonsterById(id));
            Assert.True(CombatRanges.Monster(id) > SimMonster.AttackRadius);
        }
        Assert.Null(CombatRanges.Monster(1));                              // goblins stay melee
    }

    [Fact]
    public void ARangedMonster_StopsAtItsRange_AndShoots_WhileAMeleeOneClosesIn()
    {
        var archer = new SimMonster(new Monster(22, "Dread Archer", new Stats { Strength = 8 }, "", 17), new Vector2(50, 50), 0);
        var goblin = new SimMonster(new Monster(1, "Goblin", new Stats { Strength = 8 }, "", 10), new Vector2(50, 50), 0);
        Assert.True(archer.IsRanged);
        Assert.False(goblin.IsRanged);

        var target = new AiTarget(4, new Vector2(58, 50));                  // 8 away: inside the archer's 9
        var hits = new List<int>();
        for (int i = 0; i < 30; i++)
        {
            archer.Update(0.1f, [target], Flat, hits.Add);
            goblin.Update(0.1f, [target], Flat, _ => { });
        }
        Assert.Equal(new Vector2(50, 50), archer.Position);                 // held its ground
        Assert.NotEmpty(hits);
        Assert.True(Vector2.Distance(goblin.Position, target.Position) <= SimMonster.AttackRadius + 0.3f);
    }
}
