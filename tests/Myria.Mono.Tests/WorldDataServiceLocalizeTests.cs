using Myria.Mono.Services;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// WorldDataService.Localize backs every UI-chrome string in SettingsScreen, KeybindingsScreen,
/// MainMenuScreen and WorldScreen's pause menu — none of those screens fall back to hardcoded
/// English if a key is missing, they print the raw key (e.g. "mono.settings.title") instead. A
/// key present in en.json but missing from de.json would be invisible until someone actually
/// switches the in-game language to German and reads every screen, so this pins that both files
/// carry the exact same "mono.*" key set (see TODO.md FG3 for why the rest of de.json — the
/// pre-existing but not-yet-wired-up keys — is intentionally not held to the same bar yet).
/// </summary>
public class WorldDataServiceLocalizeTests
{
    public WorldDataServiceLocalizeTests()
    {
        // Tests run in whatever language a previous test left loaded — pin it explicitly.
        WorldDataService.ReloadLocale("en");
    }

    private static Dictionary<string, string> LoadMonoKeys(string lang)
    {
        var all = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(WorldDataService.MonoLocaleDir, $"{lang}.json")))!;
        return all.Where(kv => kv.Key.StartsWith("mono.")).ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    /// <summary>
    /// Every "mono.*" UI key must exist in both languages with the same {n} placeholders. A key
    /// missing from de.json renders as its raw key on screen (Localize has no English fallback),
    /// and a placeholder-count mismatch makes string.Format throw at draw time — i.e. a crash
    /// screen, not a typo, the first time a German player reaches that line. This replaces the
    /// hand-maintained InlineData list below for coverage of the whole UI-string surface.
    /// </summary>
    [Fact]
    public void EveryMonoKeyExistsInBothLanguagesWithMatchingPlaceholders()
    {
        var en = LoadMonoKeys("en");
        var de = LoadMonoKeys("de");
        var placeholder = new System.Text.RegularExpressions.Regex(@"\{\d+\}");

        Assert.Empty(en.Keys.Except(de.Keys));
        Assert.Empty(de.Keys.Except(en.Keys));
        foreach (var (key, enValue) in en)
        {
            var enPh = placeholder.Matches(enValue).Select(m => m.Value).OrderBy(x => x).ToArray();
            var dePh = placeholder.Matches(de[key]).Select(m => m.Value).OrderBy(x => x).ToArray();
            Assert.True(enPh.SequenceEqual(dePh), $"placeholder mismatch for {key}");
        }
    }

    [Fact]
    public void LocalizeFormatSubstitutesArguments()
    {
        WorldDataService.ReloadLocale("en");
        Assert.Equal("Loading Bob...", WorldDataService.LocalizeFormat("mono.loading.loading_character", "Bob"));
    }

    [Fact]
    public void ResolvesAKnownKeyInEnglish()
    {
        WorldDataService.ReloadLocale("en");
        Assert.Equal("Settings", WorldDataService.Localize("mono.settings.title"));
    }

    [Fact]
    public void ResolvesTheSameKeyInGerman()
    {
        WorldDataService.ReloadLocale("de");
        Assert.Equal("Einstellungen", WorldDataService.Localize("mono.settings.title"));
    }

    [Fact]
    public void FallsBackToOnEnglishForAnUnknownLanguageCode()
    {
        WorldDataService.ReloadLocale("fr");
        Assert.Equal("Settings", WorldDataService.Localize("mono.settings.title"));
    }

    [Fact]
    public void UnknownKeysReturnTheRawKeyRatherThanThrowing()
    {
        WorldDataService.ReloadLocale("en");
        Assert.Equal("mono.not.a.real.key", WorldDataService.Localize("mono.not.a.real.key"));
    }

    [Theory]
    [InlineData("mono.mainmenu.single_character")]
    [InlineData("mono.mainmenu.login")]
    [InlineData("mono.mainmenu.register")]
    [InlineData("mono.mainmenu.settings")]
    [InlineData("mono.mainmenu.quit")]
    [InlineData("mono.settings.title")]
    [InlineData("mono.settings.section.display")]
    [InlineData("mono.settings.fullscreen")]
    [InlineData("mono.settings.resolution")]
    [InlineData("mono.settings.section.controls")]
    [InlineData("mono.settings.keybindings")]
    [InlineData("mono.settings.configure")]
    [InlineData("mono.settings.section.language")]
    [InlineData("mono.settings.master_volume")]
    [InlineData("mono.settings.mute")]
    [InlineData("mono.settings.apply")]
    [InlineData("mono.settings.back")]
    [InlineData("mono.keybindings.title")]
    [InlineData("mono.keybindings.reset")]
    [InlineData("mono.keybindings.reset_all")]
    [InlineData("mono.keybindings.action.move_forward")]
    [InlineData("mono.keybindings.action.skill_slot")]
    [InlineData("mono.dialogue.you")]
    [InlineData("mono.dialogue.continue")]
    [InlineData("mono.dialogue.next")]
    [InlineData("mono.dialogue.cancel")]
    [InlineData("mono.pause.title")]
    [InlineData("mono.pause.resume")]
    [InlineData("mono.pause.save")]
    [InlineData("mono.pause.settings")]
    [InlineData("mono.pause.main_menu")]
    public void EveryWiredUpUiKeyHasARealGermanTranslationNotJustTheEnglishFallback(string key)
    {
        WorldDataService.ReloadLocale("en");
        string english = WorldDataService.Localize(key);

        WorldDataService.ReloadLocale("de");
        string german = WorldDataService.Localize(key);

        Assert.NotEqual(key, german);       // present in de.json at all
        Assert.NotEqual(english, german);   // actually translated, not copy-pasted from en.json
    }
}
