using Myria.Mono.Services;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// ResolutionIndex is persisted to Data/settings.json as a bare int, so it can go out of range
/// two ways: a hand-edited or corrupted settings file, or a future release shrinking the
/// Resolutions array while an older save still points past its end. Either way,
/// CurrentResolution must clamp rather than throw — an unhandled IndexOutOfRangeException here
/// would crash the game on startup, in SettingsService.Apply(), before any UI can recover.
/// </summary>
public class AppSettingsTests
{
    [Fact]
    public void ClampsANegativeIndexToTheFirstResolution()
    {
        var settings = new AppSettings { ResolutionIndex = -1 };
        Assert.Equal(AppSettings.Resolutions[0], settings.CurrentResolution);
    }

    [Fact]
    public void ClampsAnIndexPastTheEndToTheLastResolution()
    {
        var settings = new AppSettings { ResolutionIndex = AppSettings.Resolutions.Length + 5 };
        Assert.Equal(AppSettings.Resolutions[^1], settings.CurrentResolution);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ReturnsTheMatchingResolutionForAValidIndex(int index)
    {
        var settings = new AppSettings { ResolutionIndex = index };
        Assert.Equal(AppSettings.Resolutions[index], settings.CurrentResolution);
    }
}
