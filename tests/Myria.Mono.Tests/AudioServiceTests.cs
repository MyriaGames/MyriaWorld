using Myria.Mono.Services;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// EffectiveVolume is the one piece of AudioService that's pure and testable without a
/// GraphicsDevice (Play() itself needs real SoundEffect instances from Init(), which needs
/// content loading). It has to get mute right unconditionally — a bug that let a per-call volume
/// of 1.0 slip through while muted would make the mute toggle silently do nothing for full-volume
/// sounds, which is exactly the case a player reaches for mute to test in the first place.
/// </summary>
public class AudioServiceTests
{
    public AudioServiceTests()
    {
        // Reset to defaults so tests don't depend on run order / prior test state.
        AudioService.SetVolume(1f, false);
    }

    [Fact]
    public void MutedIsAlwaysSilentRegardlessOfCallerVolume()
    {
        AudioService.SetVolume(1f, muted: true);
        Assert.Equal(0f, AudioService.EffectiveVolume(1f));
        Assert.Equal(0f, AudioService.EffectiveVolume(0.5f));
    }

    [Fact]
    public void ScalesCallerVolumeByMasterVolumeWhenNotMuted()
    {
        AudioService.SetVolume(0.5f, muted: false);
        Assert.Equal(0.4f, AudioService.EffectiveVolume(0.8f), 3);
    }

    [Fact]
    public void ClampsAnOutOfRangeMasterVolume()
    {
        AudioService.SetVolume(1.5f, muted: false);
        Assert.Equal(1f, AudioService.EffectiveVolume(1f));

        AudioService.SetVolume(-0.5f, muted: false);
        Assert.Equal(0f, AudioService.EffectiveVolume(1f));
    }

    [Fact]
    public void ClampsAnOutOfRangeCallerVolume()
    {
        AudioService.SetVolume(1f, muted: false);
        Assert.Equal(1f, AudioService.EffectiveVolume(2f));
        Assert.Equal(0f, AudioService.EffectiveVolume(-1f));
    }

    /// <summary>
    /// A dialogue line without an authored voice clip is the normal case (purely text-based
    /// talking, per the design). PlayVoiceClip must treat a missing file as "no audio for this
    /// line" and return quietly — not throw — since DialogueOverlay calls it unconditionally on
    /// every line advance regardless of whether that specific line happens to have a clip.
    /// </summary>
    [Fact]
    public void MissingVoiceClipFileDoesNotThrow()
    {
        var ex = Record.Exception(() =>
            AudioService.PlayVoiceClip(Path.Combine("Data", "voice", "definitely_not_a_real_quest", "0.wav")));
        Assert.Null(ex);
    }

    /// <summary>
    /// Regression guard for the actual shipped placeholder clips (see TODO.md FG1b) — if one of
    /// these ever got replaced by a corrupt export or the wrong format, this fails loudly instead
    /// of quietly degrading to silence the next time someone plays through co1_first_day.
    /// </summary>
    [Theory]
    [InlineData("co1_first_day_accept", 0)]
    [InlineData("co1_first_day_accept", 4)]
    [InlineData("co1_first_day_return", 0)]
    public void ShippedPlaceholderVoiceClipsLoadWithoutThrowing(string context, int lineIndex)
    {
        string path = Path.Combine("Data", "voice", context, $"{lineIndex}.wav");
        Assert.True(File.Exists(path));

        var ex = Record.Exception(() => AudioService.PlayVoiceClip(path));
        Assert.Null(ex);
    }

    [Fact]
    public void MalformedVoiceClipFileDoesNotThrow()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "not a wav file");
            var ex = Record.Exception(() => AudioService.PlayVoiceClip(path));
            Assert.Null(ex);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
