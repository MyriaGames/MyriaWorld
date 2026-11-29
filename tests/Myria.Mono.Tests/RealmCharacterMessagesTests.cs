using Myria.Mono.Services;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// SV5: what the online character screens show for the Mono realm's answers. The refusal codes
/// are the realm's (Myria.Server.MonoRealm CharactersController); every mapped key must exist,
/// or the screen would print the raw key.
/// </summary>
public class RealmCharacterMessagesTests
{
    [Theory]
    [InlineData("name_taken",    "mono.create.err.name_exists")]
    [InlineData("name_too_long", "mono.create.err.name_too_long")]
    [InlineData("name_invalid",  "mono.create.err.name_invalid")]
    [InlineData("race_invalid",  "mono.create.err.select_race")]
    [InlineData("class_invalid", "mono.create.err.select_class")]
    [InlineData("too_many",      "mono.online.err.too_many")]
    [InlineData("something_new", "mono.online.err.refused")]
    [InlineData(null,            "mono.online.err.refused")]
    public void CreateRefusals_MapToTheirMessages(string? code, string key)
        => Assert.Equal(key, RealmCharacterMessages.CreateErrorKey(RealmCallResult.Refused, code));

    [Fact]
    public void OtherOutcomes_MapToBanOrServerMessages()
    {
        Assert.Equal("mono.online.err.banned", RealmCharacterMessages.CreateErrorKey(RealmCallResult.Banned, null));
        Assert.Equal("mono.online.err.server", RealmCharacterMessages.CreateErrorKey(RealmCallResult.ServerError, null));
        Assert.Equal("mono.online.err.not_found", RealmCharacterMessages.DeleteErrorKey(RealmCallResult.NotFound));
        Assert.Equal("mono.online.err.in_play", RealmCharacterMessages.DeleteErrorKey(RealmCallResult.Refused, "in_play"));
        Assert.Equal("mono.online.err.banned", RealmCharacterMessages.DeleteErrorKey(RealmCallResult.Banned));
        Assert.Equal("mono.online.err.server", RealmCharacterMessages.DeleteErrorKey(RealmCallResult.ServerError));
    }

    [Fact]
    public void EveryMappedKeyExistsInTheMonoLocale()
    {
        var en = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(WorldDataService.MonoLocaleDir, "en.json")))!;

        var keys = new List<string>();
        foreach (var result in Enum.GetValues<RealmCallResult>())
        {
            foreach (var code in new string?[] { "name_taken", "name_too_long", "name_invalid", "race_invalid",
                                                 "class_invalid", "too_many", "other", null })
                keys.Add(RealmCharacterMessages.CreateErrorKey(result, code));
            keys.Add(RealmCharacterMessages.DeleteErrorKey(result));
        }

        // The en/de key parity is pinned by WorldDataServiceLocalizeTests.
        Assert.All(keys.Distinct(), k => Assert.True(en.ContainsKey(k), $"missing locale key {k}"));
    }
}
