using System.Text.Json;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// Same risk as MonoClassesDataTests: Mono ships its own duplicate of monsters.json rather than
/// reading Myria.Lib.Core's at runtime, so a field added only to the canonical copy (like
/// RespawnSeconds) can silently ship as "not set" in the actual game. Compares both files
/// directly rather than through GameDataFixture/MonsterService.All, which only ever load one of
/// them depending on which project is running.
/// </summary>
public class MonoMonstersDataTests
{
    private static Dictionary<int, JsonElement> LoadByField(string relDir)
    {
        string json = File.ReadAllText(Path.Combine(relDir, "monsters.json"));
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateArray()
            .ToDictionary(e => e.GetProperty("Id").GetInt32(), e => e.Clone());
    }

    [Fact]
    public void MonoShippedMonstersHaveARespawnSecondsValue()
    {
        var mono = LoadByField(Path.Combine("MonoShippedData"));
        Assert.NotEmpty(mono);
        foreach (var (id, entry) in mono)
        {
            Assert.True(entry.TryGetProperty("RespawnSeconds", out var v), $"monster {id} missing RespawnSeconds");
            Assert.True(v.GetSingle() > 0f, $"monster {id} has non-positive RespawnSeconds");
        }
    }

    [Fact]
    public void MonoShippedMonstersMatchLibCoreRespawnSeconds()
    {
        var mono = LoadByField(Path.Combine("MonoShippedData"));
        var lib  = LoadByField(Path.Combine("Data", "common"));

        Assert.Equal(lib.Count, mono.Count);
        foreach (var (id, libEntry) in lib)
        {
            Assert.True(mono.TryGetValue(id, out var monoEntry), $"monster {id} missing from Mono's copy");
            Assert.Equal(libEntry.GetProperty("RespawnSeconds").GetSingle(),
                         monoEntry.GetProperty("RespawnSeconds").GetSingle());
        }
    }
}
