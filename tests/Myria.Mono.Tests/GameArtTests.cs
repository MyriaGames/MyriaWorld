using System.Text.Json;
using Myria.Lib.Core.Services;
using Myria.Lib.Core.Services.Builder;
using Myria.Mono.Services;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>The painted art shared with Wpf: every file the lookups can ask for is shipped.</summary>
[Collection("GameData")]
public class GameArtTests
{
    private static string Art(params string[] parts) => Path.Combine(["Data", "art", .. parts]);

    [Fact]
    public void EveryPaintedItemIcon_AnItemCanAskFor_Exists_AndSomeItemsUseOne()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine("Data", "common", "items.json")));
        int painted = 0;
        foreach (var def in doc.RootElement.EnumerateArray())
        {
            string id = def.TryGetProperty("Id", out var p) ? p.GetString()! : def.GetProperty("id").GetString()!;
            if (GameArt.PaintedItemIconName(ItemFactory.CreateItem(id)) is not { } name) continue;
            painted++;
            Assert.True(File.Exists(Art("items", name + ".png")), $"{id} -> {name}.png");
        }
        Assert.True(painted > 20, $"only {painted} items have a painted icon");
    }

    [Fact]
    public void SkillIcons_AreNamedAfterRealSkills()
    {
        var ids = SkillFactory.All.Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var files = Directory.GetFiles(Art("skills"), "*.png");
        Assert.True(files.Length >= 50);
        Assert.All(files, f => Assert.Contains(Path.GetFileNameWithoutExtension(f), ids));
    }

    [Fact]
    public void Portraits_AreNamedAfterRealMonsterIds()
    {
        var files = Directory.GetFiles(Art("portraits"), "*.jpg");
        Assert.NotEmpty(files);
        Assert.All(files, f => Assert.NotNull(MonsterService.GetMonsterById(int.Parse(Path.GetFileNameWithoutExtension(f)))));
    }
}
