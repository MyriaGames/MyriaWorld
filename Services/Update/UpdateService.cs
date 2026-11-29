using System.Diagnostics;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace Myria.Mono.Services.Update;

public enum UpdateStatus { Checking, PendingConfirmation, Downloading, LaunchingInstaller, UpToDate, Declined, Skipped, Failed }

public sealed record UpdateProgress(UpdateStatus Status, double? Percent = null, string? PendingVersion = null, string? PendingNotes = null);

/// <summary>
/// The Mono client's self-update (FG7), Myria.Wpf's UpdateService adapted: checks the release
/// server for a newer build, downloads the installer, and runs it only if its SHA-256 matches the
/// manifest, it carries a valid Authenticode signature from the release certificate
/// (<see cref="TrustedSignerThumbprint"/>, the same as the WPF client's) and its signed version is
/// the announced one. A failed or offline check never blocks the game; every step goes to
/// Data/Misc/update.log.
///
/// Releases come from Myria.Mono's Setup/release.ps1, in their own folder next to the WPF ones:
///   {ReleasesBaseUrl}/latest.json             newest release: version, files, SHA-256s
///   {ReleasesBaseUrl}/{version}/{file name}   the files themselves
/// Windows only (the installer and the signature check are Windows'); debug builds don't update.
/// </summary>
public static class UpdateService
{
    public const string DefaultReleasesBaseUrl = "https://myria.myria-games.duckdns.org/downloads/mono";
    /// <summary>Overrides <see cref="DefaultReleasesBaseUrl"/> (testing against a local folder or server).</summary>
    public const string UrlVariable = "MYRIA_MONO_UPDATE_URL";
    /// <summary>"1" lets a debug build check too (testing the updater itself).</summary>
    public const string ForceVariable = "MYRIA_MONO_UPDATE_FORCE";

    /// <summary>"CN=MyriaRPG Alpha, O=Rhyen", the certificate Myria.Wpf's releases are signed with too.</summary>
    public const string TrustedSignerThumbprint = "602147A12B2E604A306C769A28A041B3322AE89B";

    public const string InstallerArguments = "/VERYSILENT /SUPPRESSMSGBOXES /CLOSEAPPLICATIONS /NORESTARTAPPLICATIONS";
    private const string PendingUpdateFile = "Data/Misc/update-pending.txt";

    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MyriaWorld-UpdateChecker");
        return client;
    }

    public static string ReleasesBaseUrl
        => Environment.GetEnvironmentVariable(UrlVariable) is { Length: > 0 } url ? url.TrimEnd('/') : DefaultReleasesBaseUrl;

    public static Version CurrentVersion => Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0, 0);

    /// <summary>Whether this build checks for updates at all.</summary>
    public static bool Enabled
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
#if DEBUG
            return Environment.GetEnvironmentVariable(ForceVariable) == "1";
#else
            return true;
#endif
        }
    }

    /// <summary>
    /// Checks and, if there's a newer release, downloads and launches its installer. Returns true
    /// when the installer was started: the caller must quit the game now (the installer starts the
    /// new version when it's done).
    /// </summary>
    /// <param name="confirmCompatBreak">Asked only when the release changes the compat tier; gets
    /// the version and notes and answers whether to install.</param>
    public static async Task<bool> CheckAndInstallAsync(IProgress<UpdateProgress> progress, Func<string, string?, Task<bool>> confirmCompatBreak)
    {
        if (!Enabled) { progress.Report(new(UpdateStatus.Skipped)); return false; }
        string? installerPath = null;
        try
        {
            Log($"Checking for updates at {ReleasesBaseUrl} ...");
            progress.Report(new(UpdateStatus.Checking));
            var manifest = await Http.GetFromJsonAsync<ReleaseManifest>($"{ReleasesBaseUrl}/latest.json", Json);
            if (!UpdateRules.TryGetInstaller(manifest, out var latest, out var installer, out var problem))
            {
                Log($"Release manifest unusable ({problem}).");
                progress.Report(new(UpdateStatus.Failed));
                return false;
            }

            var current = CurrentVersion;
            Log($"Current version {current}, latest {latest}.");
            if (!UpdateRules.IsNewer(latest, current))
            {
                TryDelete(PendingUpdateFile);
                progress.Report(new(UpdateStatus.UpToDate));
                return false;
            }
            if (!UpdateRules.ShouldAttemptUpdate(ReadPending(), latest, DateTime.UtcNow, out var skip))
            {
                Log($"Not updating now: {skip}.");
                progress.Report(new(UpdateStatus.Failed));
                return false;
            }

            string notes = UpdateRules.PickNotes(manifest!.Notes, SettingsService.Current.Language) ?? "";
            if (!UpdateRules.SameCompatTier(latest, current))
            {
                progress.Report(new(UpdateStatus.PendingConfirmation, PendingVersion: manifest.Version, PendingNotes: notes));
                if (!await confirmCompatBreak(manifest.Version!, notes))
                {
                    Log("The player declined the compat-breaking update.");
                    progress.Report(new(UpdateStatus.Declined));
                    return false;
                }
            }

            var url = $"{ReleasesBaseUrl}/{Uri.EscapeDataString(manifest.Version!)}/{Uri.EscapeDataString(installer.Name!)}";
            installerPath = Path.Combine(Path.GetTempPath(), $"MyriaWorld_Setup_{manifest.Version}_{Environment.ProcessId}.exe");
            Log($"Downloading {url} -> {installerPath}");
            progress.Report(new(UpdateStatus.Downloading, 0));
            string sha256 = await DownloadAsync(url, installerPath, progress);

            if (!string.Equals(sha256, installer.Sha256, StringComparison.OrdinalIgnoreCase))
                return Fail($"checksum mismatch: expected {installer.Sha256}, got {sha256}");
            if (!File.Exists(installerPath))
                return Fail("the downloaded installer vanished (antivirus?)");
            if (!OperatingSystem.IsWindows() || !AuthenticodeVerifier.IsSignedBy(installerPath, TrustedSignerThumbprint, out var signature))
                return Fail("installer signature rejected");
            var installerVersion = FileVersionInfo.GetVersionInfo(installerPath).ProductVersion;
            if (!UpdateRules.IsAcceptableInstallerVersion(manifest.Version!, installerVersion, current, out var versionProblem))
                return Fail($"installer version rejected: {versionProblem}");

            Log($"Checksum OK, {signature}; launching the installer.");
            progress.Report(new(UpdateStatus.LaunchingInstaller));
            WritePending(latest, DateTime.UtcNow);
            Process.Start(new ProcessStartInfo { FileName = installerPath, Arguments = InstallerArguments, UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            Log($"Update check failed: {ex}");
            progress.Report(new(UpdateStatus.Failed));
            if (installerPath is not null) TryDelete(installerPath);
            return false;
        }

        bool Fail(string why)
        {
            Log($"{why} - aborting.");
            if (installerPath is not null) TryDelete(installerPath);
            progress.Report(new(UpdateStatus.Failed));
            return false;
        }
    }

    private static async Task<string> DownloadAsync(string url, string path, IProgress<UpdateProgress> progress)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        long? total = response.Content.Headers.ContentLength;
        await using var stream = await response.Content.ReadAsStreamAsync();
        await using var file = File.Create(path);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long done = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer)) > 0)
        {
            await file.WriteAsync(buffer.AsMemory(0, read));
            sha.AppendData(buffer, 0, read);
            done += read;
            progress.Report(new(UpdateStatus.Downloading, total is > 0 ? done * 100.0 / total.Value : null));
        }
        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }

    private static string? ReadPending()
    {
        try { return File.Exists(PendingUpdateFile) ? File.ReadAllText(PendingUpdateFile) : null; }
        catch { return null; }
    }

    private static void WritePending(Version version, DateTime nowUtc)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PendingUpdateFile)!);
            File.WriteAllText(PendingUpdateFile, $"{version}|{nowUtc:O}");
        }
        catch { /* only disables the retry guard */ }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
    }

    private static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory("Data/Misc");
            File.AppendAllText("Data/Misc/update.log", $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch { /* logging must never throw */ }
    }
}
