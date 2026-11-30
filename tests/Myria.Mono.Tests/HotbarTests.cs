using Microsoft.Xna.Framework;
using Myria.Lib.Core.Entities;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Services.Builder;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Services;
using Myria.Mono.UI;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>The hotbar (skills and items per character) and the bottom-right window icons.</summary>
[Collection("GameData")]
public class HotbarTests
{
    private static Character Knight(int level)
    {
        var c = new Character("HotbarTest", new Stats { Strength = 10, Endurance = 10 }) { Class = CharacterClass.Knight, Level = level };
        SkillFactory.UpdateSkills(c);
        return c;
    }

    [Fact]
    public void AFreshBar_HoldsTheSkillsInOrder_LikeTheOldSkillBar()
    {
        var c = Knight(10);
        var bar = Hotbar.For(c);
        for (int i = 0; i < c.Skills.Count; i++) Assert.Equal(HotbarEntry.Skill(c.Skills[i].Id), bar[i]);
        Assert.Null(bar[Hotbar.Size - 1]);
    }

    [Fact]
    public void Setting_MovesAThing_OneSlotEach_AndSwapsWhatWasThere()
    {
        var c = Knight(10);
        var bar = Hotbar.For(c);
        var first = bar[0]!.Value;
        var second = bar[1]!.Value;
        bar.Set(1, first);
        Assert.Equal(first, bar[1]);
        Assert.Equal(second, bar[0]);

        var potion = HotbarEntry.Item("t1_healing_potion");
        bar.Set(11, potion);
        bar.Set(10, potion);
        Assert.Equal(potion, bar[10]);
        Assert.Null(bar[11]);
        Assert.Equal(1, Enumerable.Range(0, Hotbar.Size).Count(i => bar[i] == potion));
    }

    [Fact]
    public void ANewSkill_GoesOnTheBarOnce_ATakenOffOneStaysOff()
    {
        var c = Knight(1);
        var bar = Hotbar.For(c);
        int before = c.Skills.Count;
        c.Level = 25;
        SkillFactory.UpdateSkills(c);
        Assert.True(c.Skills.Count > before);

        Assert.True(bar.Sync(c));
        foreach (var s in c.Skills) Assert.True(bar.IndexOf(HotbarEntry.Skill(s.Id)) >= 0);

        int slot = bar.IndexOf(HotbarEntry.Skill(c.Skills[^1].Id));
        bar.Clear(slot);
        Assert.False(bar.Sync(c));
        Assert.Null(bar[slot]);
    }

    [Fact]
    public void AClassChange_TakesTheOldSkillsOff_AndPutsTheNewOnes()
    {
        var c = Knight(10);
        var bar = Hotbar.For(c);
        bar.Set(11, HotbarEntry.Item("t1_healing_potion"));
        c.Class = CharacterClass.Cleric;
        SkillFactory.UpdateSkills(c);
        bar.Sync(c);
        for (int i = 0; i < Hotbar.Size; i++)
            if (bar[i] is { Kind: HotbarKind.Skill } e) Assert.Contains(c.Skills, s => s.Id == e.Id);
        foreach (var s in c.Skills) Assert.True(bar.IndexOf(HotbarEntry.Skill(s.Id)) >= 0);
        Assert.Equal(HotbarEntry.Item("t1_healing_potion"), bar[11]);

        c.Class = CharacterClass.Knight;   // and back: the knight's skills return
        SkillFactory.UpdateSkills(c);
        bar.Sync(c);
        foreach (var s in c.Skills) Assert.True(bar.IndexOf(HotbarEntry.Skill(s.Id)) >= 0);
    }

    [Fact]
    public void TheBar_SurvivesSaving()
    {
        var c = Knight(10);
        var bar = Hotbar.For(c);
        bar.Swap(0, 5);
        bar.Set(9, HotbarEntry.Item("t1_mana_potion"));
        var loaded = Hotbar.Load(bar.Save(), c);
        for (int i = 0; i < Hotbar.Size; i++) Assert.Equal(bar[i], loaded[i]);
        Assert.Null(HotbarEntry.Decode("rubbish"));
    }

    [Fact]
    public void Items_ShowWhatTheBagHolds_OnlyConsumablesAreUsed()
    {
        var c = Knight(10);
        var potions = ItemFactory.CreateItem("t1_healing_potion")!;
        potions.StackSize = 4;
        c.Inventory.AddItem(potions, c);
        c.Inventory.AddItem(ItemFactory.CreateItem("iron_ore")!, c);
        Assert.Equal(4, Hotbar.CountOf(c, "t1_healing_potion"));
        Assert.True(Hotbar.UsableIndex(c, "t1_healing_potion") >= 0);
        Assert.Equal(-1, Hotbar.UsableIndex(c, "iron_ore"));
        Assert.Equal(0, Hotbar.CountOf(c, "t1_mana_potion"));
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1600, 900)]
    [InlineData(1920, 1080)]
    public void TheHotbarAndTheIcons_FitTheScreen_WithoutOverlapping(int sw, int sh)
    {
        var bar = ShortcutBar.HotbarBounds(sw, sh);
        var icons = ShortcutBar.Bounds(sw, sh);
        Assert.False(bar.Intersects(icons));
        Assert.True(bar.Left >= 0 && icons.Right <= sw && bar.Bottom <= sh && icons.Bottom <= sh);
        Assert.Equal(0, ShortcutBar.HotbarSlotAt(ShortcutBar.HotbarSlotRect(0, sw, sh).Center, sw, sh));
        Assert.Equal(Shortcut.Social, ShortcutBar.At(ShortcutBar.ButtonRect(ShortcutBar.All.Length - 1, sw, sh).Center, sw, sh));
        Assert.Null(ShortcutBar.At(new Point(sw / 2, sh / 2), sw, sh));
    }

    [Theory]
    [InlineData("D1", "1")]
    [InlineData("D0", "0")]
    [InlineData("OemMinus", "-")]
    [InlineData("OemPlus", "=")]
    [InlineData("NumPad4", "Num4")]
    [InlineData("Q", "Q")]
    public void KeyNames_ReadAsPlayersKnowThem(string stored, string shown)
        => Assert.Equal(shown, ShortcutBar.KeyName(stored));

    [Fact]
    public void TwelveSlotKeys_AllDifferent_NewOnesOnZeroMinusEquals()
    {
        var keys = new MonoKeybindings().HotbarKeys();
        Assert.Equal(Hotbar.Size, keys.Length);
        Assert.Equal(keys.Length, keys.Distinct().Count());
        Assert.Equal(["D0", "OemMinus", "OemPlus"], keys[9..]);
    }
}
