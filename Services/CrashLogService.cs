namespace Myria.Mono.Services;

/// <summary>
/// Writes crash details to a log file outside the app's own directory (which may be read-only
/// once published) so a failure can be diagnosed after the fact even when nothing on screen
/// could show the details — e.g. a startup failure before any window exists, or a double-fault
/// where the error screen itself throws. Deliberately has no dependency on anything that could
/// itself be the thing that's broken (settings, localization, game data).
/// </summary>
public static class CrashLogService
{
    private static string LogDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Myria.Mono", "crash-logs");

    /// <summary>Writes the crash log and returns its path, or "" if even that failed.</summary>
    public static string Write(string step, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(LogDir);
            string path = Path.Combine(LogDir, $"crash-{DateTime.Now:yyyyMMdd-HHmmss-fff}.txt");
            File.WriteAllText(path, $"Step: {step}\nTime: {DateTime.Now:O}\n\n{ex}");
            return path;
        }
        catch
        {
            return "";
        }
    }
}
