using Myria.Lib.Core.Entities.Characters;
using Myria.Mono.Lib.Characters;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>v0.3: a new character starts in its class's full starting set, as in Wpf and the classic realm.</summary>
[Collection("GameData")]
public class StartingGearTests
{
    [Theory]
    [InlineData("Knight")]
    [InlineData("Barbarian")]
    [InlineData("ElementalMage")]
    public void ANewCharacter_StartsWithAWeapon_AndArmour_AtFullHp(string cls)
    {
        var race = RaceProfile.All.First(r => CharacterCreation.IsSelectableClass(r.Key, cls)).Key;
        var c = CharacterCreation.CreateNew("Gear", race, cls);
        Assert.NotNull(c.WeaponSlot);
        Assert.True(c.Equipped.Count >= 5, $"{cls} wears {c.Equipped.Count} pieces");
        Assert.Equal(c.MaxHealth, c.CurrentHealth);
        Assert.Equal(c.MaxMana, c.CurrentMana);
    }
}
