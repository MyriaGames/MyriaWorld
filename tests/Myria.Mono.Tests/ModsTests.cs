using Myria.Lib.Core.Services.Builder;
using Myria.Lib.Core.Systems.Mods;
using Myria.Mono.Services;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>FG6: mods in the Mono client apply to offline play only (gameplay data), and switch.</summary>
[Collection("GameData")]
public class ModsTests : IDisposable
{
    private readonly string _mods = Path.Combine(Path.GetTempPath(), $"mono-mods-{Guid.NewGuid():N}");

    public ModsTests()
    {
        // A gameplay mod renaming the iron sword (merged into Lib's items.json by ModLoader).
        var mod = Path.Combine(_mods, "sword_rename");
        Directory.CreateDirectory(Path.Combine(mod, "Data", "common"));
        File.WriteAllText(Path.Combine(mod, "mod.json"),
            """{ "id": "sword_rename", "name": "Sword Rename", "version": "1.0.0", "enabled": true }""");
        File.WriteAllText(Path.Combine(mod, "Data", "common", "items.json"),
            """[ { "Id": "iron_sword", "Name": "item.modded_sword" } ]""");
        ModLoader.Load(_mods);
    }

    public void Dispose()
    {
        var empty = Path.Combine(_mods, "..", $"mono-mods-empty-{Guid.NewGuid():N}");
        Directory.CreateDirectory(empty);
        ModLoader.Load(empty);
        WorldDataService.Load();                      // back to the plain data for the other tests
        try { Directory.Delete(_mods, true); Directory.Delete(empty, true); } catch { /* temp */ }
    }

    private static string SwordName() => ItemFactory.CreateItem("iron_sword")!.Name;

    [Fact]
    public void AGameplayMod_AppliesOffline_ButNotOnline()
    {
        var mod = Assert.Single(ModLoader.AllMods);
        Assert.False(mod.IsVisualOnly);

        WorldDataService.Load(online: false);
        Assert.Equal("item.modded_sword", SwordName());

        WorldDataService.EnsureLoaded(online: true);  // the realm's data: unmodded
        Assert.True(WorldDataService.LoadedOnline);
        Assert.NotEqual("item.modded_sword", SwordName());
    }

    [Fact]
    public void TurningAModOff_IsSavedInItsManifest_AndTheNextOfflineLoadIsPlain()
    {
        ModService.SetEnabled(ModLoader.AllMods.Single(), false);
        Assert.False(ModLoader.AllMods.Single().IsEnabled);
        Assert.Contains("\"enabled\": false", File.ReadAllText(Path.Combine(_mods, "sword_rename", "mod.json")));

        WorldDataService.Load(online: false);
        Assert.NotEqual("item.modded_sword", SwordName());
    }
}
