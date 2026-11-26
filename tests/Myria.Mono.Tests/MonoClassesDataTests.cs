using System.Text.Json;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// Myria.Mono keeps its own duplicate of Data/common/classes.json rather than reading
/// Myria.Lib.Core's copy at runtime (same duplication pattern as its locale files). When
/// attackRange was added for ranged-class combat reach, it was initially only added to
/// Myria.Lib.Core's canonical file — Mono's own shipped copy silently kept every class at melee
/// range until caught by hand. This reads Mono's actual shipped file directly (not through
/// GameDataFixture/ClassProfile.All, which load Lib.Core's copy) so a future edit to only one of
/// the two files fails a test instead of silently shipping wrong data.
/// </summary>
public class MonoClassesDataTests
{
    private static JsonElement[] LoadMonoClasses()
    {
        string json = File.ReadAllText(Path.Combine("MonoShippedData", "classes.json"));
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateArray().Select(e => e.Clone()).ToArray();
    }

    private static float? AttackRangeOf(JsonElement[] classes, string classId)
    {
        var entry = classes.First(e => e.GetProperty("class").GetString() == classId);
        return entry.TryGetProperty("attackRange", out var v) ? v.GetSingle() : null;
    }

    [Theory]
    [InlineData("Archer", 10f)]
    [InlineData("Hunter", 10f)]
    [InlineData("ElementalMage", 8f)]
    [InlineData("ArcanMage", 8f)]
    [InlineData("RunicMage", 8f)]
    public void RangedClassesHaveALongerAttackRangeInTheShippedFile(string classId, float expected)
    {
        var classes = LoadMonoClasses();
        Assert.Equal(expected, AttackRangeOf(classes, classId));
    }

    [Theory]
    [InlineData("Knight")]
    [InlineData("Fighter")]
    [InlineData("Barbarian")]
    [InlineData("Rogue")]
    public void MeleeClassesHaveNoAttackRangeOverrideInTheShippedFile(string classId)
    {
        // No override means ClassProfile.AttackRange's C# default (2.4f, melee) applies — asserting
        // "field absent" here (not "field equals 2.4") is what actually catches someone
        // accidentally pasting an explicit melee value that then drifts from the real default.
        var classes = LoadMonoClasses();
        Assert.Null(AttackRangeOf(classes, classId));
    }
}
