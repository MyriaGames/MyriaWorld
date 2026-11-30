using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.NPCs;
using Myria.Lib.Core.Services.Manager;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Actions;
using Myria.Mono.Lib.Actions;
using Myria.Mono.UI;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>The rules behind the character, jobs and quest windows (Wpf's Character, Jobs and quest
/// list pages): stat points, choosing a job without its NPC, and repeatable quests from the list.</summary>
[Collection("GameData")]
public class WindowActionsTests
{
    private const string Repeatable = "royas_highland_patrol";   // villager_ceralith, level 4

    private readonly Character _player = new("WindowTest", new Stats { Strength = 10, Endurance = 10, Spirit = 10 })
        { Class = CharacterClass.Knight, Level = 5 };
    private bool _npcHere;

    private LocalGameActions Actions => new(_player, () => 1, _ => _npcHere, () => false);
    private static GameActionResult Run(Task<GameActionResult> t) => t.GetAwaiter().GetResult();

    // ── Attributes ────────────────────────────────────────────────────────────

    [Fact]
    public void APoint_GoesIntoAStat_AndComesBack_NeverMoreThanTheLevelsGave()
    {
        _player.RecalculateUnusedPoints();
        Assert.Equal(4, _player.Stats.UnusedPoints);                  // one per level from level 2
        int str = _player.TotalSTR;

        Assert.True(Run(Actions.AllocateStatAsync("STR", +1)).Success);
        Assert.Equal(str + 1, _player.TotalSTR);
        Assert.Equal(3, _player.Stats.UnusedPoints);

        Assert.True(Run(Actions.AllocateStatAsync("str", -1)).Success);
        Assert.Equal(str, _player.TotalSTR);
        Assert.Equal("nothing_to_refund", Run(Actions.AllocateStatAsync("STR", -1)).Reason);

        for (int i = 0; i < 4; i++) Assert.True(Run(Actions.AllocateStatAsync("DEX", +1)).Success);
        Assert.Equal("no_points", Run(Actions.AllocateStatAsync("DEX", +1)).Reason);
        Assert.Equal("unknown_stat", Run(Actions.AllocateStatAsync("LUCK", +1)).Reason);
        Assert.Equal("invalid_amount", Run(Actions.AllocateStatAsync("DEX", +5)).Reason);
    }

    [Fact]
    public void TakingEnduranceBack_KeepsHpWithinTheNewMaximum()
    {
        _player.RecalculateUnusedPoints();
        Run(Actions.AllocateStatAsync("END", +1));
        _player.CurrentHealth = _player.MaxHealth;
        Assert.True(Run(Actions.AllocateStatAsync("END", -1)).Success);
        Assert.Equal(_player.MaxHealth, _player.CurrentHealth);
    }

    // ── Jobs ──────────────────────────────────────────────────────────────────

    [Fact]
    public void AJob_IsChosenFromTheWindow_WithoutItsNpc_ThenTheCooldownHolds_StoppingIsFree()
    {
        _player.LastJobChanged = DateTime.MinValue;
        Assert.True(Run(Actions.ChooseJobAsync("miner")).Success);
        Assert.Equal("miner", _player.ActiveJobId);
        Assert.Equal("job_already_active", Run(Actions.ChooseJobAsync("miner")).Reason);
        Assert.Equal("job_cooldown", Run(Actions.ChooseJobAsync("woodcutter")).Reason);
        Assert.True(Run(Actions.ChooseJobAsync(null)).Success);
        Assert.Null(_player.ActiveJobId);
        Assert.Equal("no_active_job", Run(Actions.ChooseJobAsync(null)).Reason);
        Assert.Equal("no_job", Run(Actions.ChooseJobAsync("astronaut")).Reason);
    }

    [Theory]
    [InlineData(3, 4, 0, "3d 4h")]
    [InlineData(0, 5, 12, "5h 12m")]
    [InlineData(0, 0, 40, "40m")]
    public void TheCooldown_ReadsInDaysHoursOrMinutes(int d, int h, int m, string expected)
        => Assert.Equal(expected, JobsOverlay.FormatCooldown(new TimeSpan(d, h, m, 0)));

    // ── Quests ────────────────────────────────────────────────────────────────

    [Fact]
    public void ARepeatableQuest_NeedsItsNpcTheFirstTime_AfterThatTheQuestWindowWill()
    {
        Assert.Equal("npc_not_here", Run(Actions.AcceptQuestAsync(Repeatable)).Reason);

        _player.RepeatableQuestRecords[Repeatable] = new RepeatRecord { TimesCompleted = 1 };
        Assert.True(Run(Actions.AcceptQuestAsync(Repeatable)).Success);
        Assert.Contains(_player.ActiveQuests, q => q.Id == Repeatable);
        Assert.Equal("objectives_not_met", Run(Actions.TurnInQuestAsync(Repeatable)).Reason);   // not npc_not_here
    }

    [Fact]
    public void TheAvailableTab_ListsTakeableQuests_NotActiveOnes()
    {
        var available = QuestLogOverlay.AvailableFor(_player);
        Assert.Contains(available, q => q.Id == Repeatable);
        Assert.All(available, q => Assert.True(q.RequiredLevel <= _player.Level));

        _npcHere = true;
        Assert.True(Run(Actions.AcceptQuestAsync(Repeatable)).Success);
        Assert.DoesNotContain(QuestLogOverlay.AvailableFor(_player), q => q.Id == Repeatable);
    }
}
