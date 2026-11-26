using System.Text.Json;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// Mono's world monsters respawn after <c>RespawnSeconds</c> (WorldMonster), a field the
/// turn-based clients don't need. Mono now ships Myria.Lib.Core's monsters.json directly (it used
/// to keep a drifting copy), so this pins that the shared data keeps providing the value for
/// every monster: a missing one would make Mono monsters never come back.
/// </summary>
public class MonoMonstersDataTests
{
    private static Dictionary<int, JsonElement> LoadShippedMonsters()
    {
        string json = File.ReadAllText(Path.Combine("Data", "common", "monsters.json"));
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateArray()
            .ToDictionary(e => e.GetProperty("Id").GetInt32(), e => e.Clone());
    }

    [Fact]
    public void EveryShippedMonsterHasAPositiveRespawnSeconds()
    {
        var monsters = LoadShippedMonsters();
        Assert.NotEmpty(monsters);
        foreach (var (id, entry) in monsters)
        {
            Assert.True(entry.TryGetProperty("RespawnSeconds", out var v), $"monster {id} missing RespawnSeconds");
            Assert.True(v.GetSingle() > 0f, $"monster {id} has non-positive RespawnSeconds");
        }
    }
}
