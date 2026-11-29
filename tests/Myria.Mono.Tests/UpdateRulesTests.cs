using Myria.Mono.Services.Update;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>FG7: the self-update's decisions (ported from Myria.Wpf's UpdateService).</summary>
public class UpdateRulesTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static ReleaseManifest Manifest(string version = "0.3.1", string name = "MyriaWorld_Setup_0.3.1.exe", string? sha = Sha, string kind = "client-installer")
        => new() { Version = version, Files = [new ReleaseFile { Kind = kind, Name = name, Sha256 = sha }] };

    [Fact]
    public void AManifest_NeedsAVersion_AndASaneInstallerEntry()
    {
        Assert.True(UpdateRules.TryGetInstaller(Manifest(), out var v, out var file, out _));
        Assert.Equal((new Version(0, 3, 1), "MyriaWorld_Setup_0.3.1.exe"), (v, file.Name));

        Assert.False(UpdateRules.TryGetInstaller(null, out _, out _, out _));
        Assert.False(UpdateRules.TryGetInstaller(Manifest(version: "latest"), out _, out _, out _));
        Assert.False(UpdateRules.TryGetInstaller(Manifest(kind: "server-linux"), out _, out _, out _));
        Assert.False(UpdateRules.TryGetInstaller(Manifest(name: "../evil.exe"), out _, out _, out _));
        Assert.False(UpdateRules.TryGetInstaller(Manifest(name: "MyriaRPG_Setup_0.3.1.exe"), out _, out _, out _));   // WPF's, not ours
        Assert.False(UpdateRules.TryGetInstaller(Manifest(sha: "abc"), out _, out _, out _));
    }

    [Fact]
    public void Versions_CompareWithMissingPartsAsZero_AndTheCompatTierIsMajorMinorCompatBreak()
    {
        Assert.True(UpdateRules.IsNewer(new Version(0, 3, 1), new Version(0, 3, 0, 0)));
        Assert.False(UpdateRules.IsNewer(new Version(0, 3, 0), new Version(0, 3, 0, 0)));
        Assert.True(UpdateRules.SameCompatTier(new Version(0, 3, 0, 5), new Version(0, 3, 0, 0)));   // a patch
        Assert.False(UpdateRules.SameCompatTier(new Version(0, 3, 1), new Version(0, 3, 0, 9)));     // asks first
    }

    [Fact]
    public void TheInstallersOwnVersion_MustBeTheAnnouncedOne_AndNewer()
    {
        var current = new Version(0, 3, 0, 0);
        Assert.True(UpdateRules.IsAcceptableInstallerVersion("0.3.1", "0.3.1", current, out _));
        Assert.False(UpdateRules.IsAcceptableInstallerVersion("0.3.1", "0.3.0", current, out _));    // relabelled old installer
        Assert.False(UpdateRules.IsAcceptableInstallerVersion("0.3.0", "0.3.0", current, out _));    // not newer
        Assert.False(UpdateRules.IsAcceptableInstallerVersion("0.3.1", null, current, out _));
    }

    [Fact]
    public void AnInstallThatDidntTake_IsNotRetriedForAWhile()
    {
        var now = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
        var latest = new Version(0, 3, 1);
        Assert.True(UpdateRules.ShouldAttemptUpdate(null, latest, now, out _));
        Assert.False(UpdateRules.ShouldAttemptUpdate($"0.3.1|{now.AddMinutes(-5):O}", latest, now, out _));
        Assert.True(UpdateRules.ShouldAttemptUpdate($"0.3.1|{now.AddMinutes(-31):O}", latest, now, out _));
        Assert.True(UpdateRules.ShouldAttemptUpdate($"0.3.0|{now.AddMinutes(-5):O}", latest, now, out _));   // a newer release since
    }

    [Fact]
    public void Notes_PreferTheUiLanguage_ThenEnglish()
    {
        var notes = new Dictionary<string, string> { ["en"] = "Fixed", ["de"] = "Behoben" };
        Assert.Equal("Behoben", UpdateRules.PickNotes(notes, "de"));
        Assert.Equal("Fixed", UpdateRules.PickNotes(notes, "fr"));
        Assert.Null(UpdateRules.PickNotes(null, "en"));
    }
}
