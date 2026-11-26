using System.Text.Json;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// Mono's real-time combat reach comes from <c>attackRange</c> in classes.json, a field only Mono
/// uses. Mono now ships Myria.Lib.Core's classes.json directly; its old duplicate once silently
/// kept every class at melee range. This pins the ranges in the shared file, so an edit there
/// that drops or changes them fails a test instead of quietly changing Mono's combat.
/// </summary>
public class MonoClassesDataTests
{
    private static JsonElement[] LoadMonoClasses()
    {
        string json = File.ReadAllText(Path.Combine("Data", "common", "classes.json"));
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
