using Myria.Mono.Services;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// KeybindingsScreen calls SettingsService.Save() after every single rebind (no batched "Apply"
/// step), so a round-trip bug here means a player's remapped key silently reverts to the default
/// the next time the game starts — indistinguishable from the rebind never having worked, and
/// easy to miss in manual testing since the UI itself shows the change immediately (from the
/// in-memory object) regardless of whether the write to disk actually round-trips.
/// </summary>
public class SettingsServiceKeybindingsTests
{
    [Fact]
    public void ARebindSurvivesASaveAndLoadRoundTrip()
    {
        var original = SettingsService.Current.Keybindings.Interact;
        try
        {
            SettingsService.Current.Keybindings.Interact = "H";
            SettingsService.Save();

            SettingsService.Load();

            Assert.Equal("H", SettingsService.Current.Keybindings.Interact);
        }
        finally
        {
            SettingsService.Current.Keybindings.Interact = original;
            SettingsService.Save();
        }
    }

    [Fact]
    public void ALanguageChangeSurvivesASaveAndLoadRoundTrip()
    {
        var original = SettingsService.Current.Language;
        try
        {
            SettingsService.Current.Language = "de";
            SettingsService.Save();

            SettingsService.Load();

            Assert.Equal("de", SettingsService.Current.Language);
        }
        finally
        {
            SettingsService.Current.Language = original;
            SettingsService.Save();
        }
    }

    [Fact]
    public void AudioSettingsSurviveASaveAndLoadRoundTrip()
    {
        var originalVolume = SettingsService.Current.MasterVolume;
        var originalMuted  = SettingsService.Current.Muted;
        try
        {
            SettingsService.Current.MasterVolume = 0.3f;
            SettingsService.Current.Muted        = true;
            SettingsService.Save();

            SettingsService.Load();

            Assert.Equal(0.3f, SettingsService.Current.MasterVolume, 3);
            Assert.True(SettingsService.Current.Muted);
        }
        finally
        {
            SettingsService.Current.MasterVolume = originalVolume;
            SettingsService.Current.Muted        = originalMuted;
            SettingsService.Save();
        }
    }

    [Fact]
    public void UnsetSkillSlotsKeepTheirDefaultAfterARoundTrip()
    {
        var original = SettingsService.Current.Keybindings.Interact;
        try
        {
            // Changing one field must not disturb sibling fields on the same save/load cycle.
            SettingsService.Current.Keybindings.Interact = "H";
            SettingsService.Save();
            SettingsService.Load();

            Assert.Equal("D1", SettingsService.Current.Keybindings.SkillSlot1);
            Assert.Equal("W",  SettingsService.Current.Keybindings.MoveForward);
        }
        finally
        {
            SettingsService.Current.Keybindings.Interact = original;
            SettingsService.Save();
        }
    }
}
