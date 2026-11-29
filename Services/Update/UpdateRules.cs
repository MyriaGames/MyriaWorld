using System.Globalization;
using System.Text.RegularExpressions;

namespace Myria.Mono.Services.Update;

/// <summary>latest.json, written by Setup/release.ps1: the newest release, its notes and files.</summary>
public sealed class ReleaseManifest
{
    public string? Version { get; set; }
    public string? Date { get; set; }
    public Dictionary<string, string>? Notes { get; set; }
    public List<ReleaseFile>? Files { get; set; }
}

public sealed class ReleaseFile
{
    public string? Kind { get; set; }
    public string? Name { get; set; }
    public string? Sha256 { get; set; }
    public long Size { get; set; }
}

/// <summary>
/// The pure decisions of the self-update (FG7), ported from Myria.Wpf's UpdateService so both
/// clients judge a release the same way: a usable manifest, a newer version, whether a release
/// changes the compat tier (Major.Minor.CompatBreak, asked about first), the installer's own signed
/// version matching the announced one (no downgrade by relabelling an old installer), and the
/// retry guard against an install that didn't take.
/// </summary>
public static class UpdateRules
{
    /// <summary>The release script's installer name; anything else from the server is refused.</summary>
    public static readonly Regex InstallerNamePattern = new(@"^MyriaWorld_Setup[A-Za-z0-9._-]*\.exe$", RegexOptions.CultureInvariant);
    private static readonly Regex Sha256Pattern = new(@"^[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant);
    private static readonly Regex VersionPattern = new(@"^\d+(\.\d+){1,3}$", RegexOptions.CultureInvariant);

    /// <summary>How long an update just handed to the installer isn't retried if we're still old.</summary>
    public static readonly TimeSpan RetryCooldown = TimeSpan.FromMinutes(30);

    public static bool TryGetInstaller(ReleaseManifest? manifest, out Version version, out ReleaseFile installer, out string problem)
    {
        version = new Version(0, 0);
        installer = new ReleaseFile();
        if (manifest is null) { problem = "empty manifest"; return false; }
        if (string.IsNullOrWhiteSpace(manifest.Version) || !VersionPattern.IsMatch(manifest.Version)
            || !Version.TryParse(manifest.Version, out var parsed))
        { problem = $"invalid version '{manifest.Version}'"; return false; }
        var file = manifest.Files?.FirstOrDefault(f => f.Kind == "client-installer");
        if (file is null) { problem = "no client-installer entry"; return false; }
        if (file.Name is null || !InstallerNamePattern.IsMatch(file.Name)) { problem = $"unexpected installer name '{file.Name}'"; return false; }
        if (file.Sha256 is null || !Sha256Pattern.IsMatch(file.Sha256)) { problem = "missing or malformed SHA-256"; return false; }
        version = parsed;
        installer = file;
        problem = "";
        return true;
    }

    /// <summary>Missing components count as 0: "0.3.1" is newer than 0.3.0.0 and equal to 0.3.1.0.</summary>
    public static bool IsNewer(Version latest, Version current) => Norm(latest) > Norm(current);

    /// <summary>Same Major.Minor.CompatBreak: a patch, installed without asking.</summary>
    public static bool SameCompatTier(Version a, Version b)
        => a.Major == b.Major && a.Minor == b.Minor && Math.Max(a.Build, 0) == Math.Max(b.Build, 0);

    /// <summary>The installer's signed version must be the announced one and newer than the running client.</summary>
    public static bool IsAcceptableInstallerVersion(string manifestVersion, string? installerVersion, Version current, out string problem)
    {
        var text = installerVersion?.Trim() ?? "";
        if (!VersionPattern.IsMatch(text) || !Version.TryParse(text, out var inInstaller))
        { problem = $"installer has no usable version ('{text}')"; return false; }
        if (!Version.TryParse(manifestVersion, out var announced))
        { problem = $"invalid manifest version '{manifestVersion}'"; return false; }
        if (Norm(inInstaller) != Norm(announced))
        { problem = $"installer is version {text}, but {manifestVersion} was announced"; return false; }
        if (!IsNewer(inInstaller, current))
        { problem = $"installer version {text} is not newer than the running {current}"; return false; }
        problem = "";
        return true;
    }

    /// <summary>False if <paramref name="latest"/> was handed to the installer less than
    /// <see cref="RetryCooldown"/> ago and we're still old: that install didn't take.</summary>
    public static bool ShouldAttemptUpdate(string? pending, Version latest, DateTime nowUtc, out string reason)
    {
        reason = "";
        var parts = pending?.Trim().Split('|');
        if (parts is not { Length: 2 } || !Version.TryParse(parts[0], out var pendingVersion)
            || !DateTime.TryParse(parts[1], CultureInfo.InvariantCulture,
                                  DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var launchedUtc))
            return true;
        if (pendingVersion != latest) return true;
        var age = nowUtc - launchedUtc;
        if (age < TimeSpan.Zero || age >= RetryCooldown) return true;
        reason = $"the installer for {latest} was started {age.TotalMinutes:0} min ago but this is still the old version";
        return false;
    }

    /// <summary>Release notes in the UI language if present, else English, else any.</summary>
    public static string? PickNotes(Dictionary<string, string>? notes, string language)
    {
        if (notes is null || notes.Count == 0) return null;
        return notes.TryGetValue(language, out var n) ? n : notes.TryGetValue("en", out var en) ? en : notes.Values.First();
    }

    private static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
}
