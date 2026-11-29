using System.Text.Json;
using System.Text.Json.Nodes;
using Myria.Lib.Core.Systems.Mods;

namespace Myria.Mono.Services;

/// <summary>
/// Mods for the Mono client (FG6), on Myria.Lib's shared <see cref="ModLoader"/> (the same mod folders
/// and mod.json format as Myria.Wpf). User decision 2026-11-29: <b>offline only</b> for gameplay. Mods
/// that change game data (Data/common) apply to offline play; online the realm runs the world with
/// its own data, so the client loads unmodified data there (<see cref="ModLoader.MultiplayerMode"/>).
/// Visual mods (locales, icons) apply in both. Mods live in Data/Mods next to the game.
/// </summary>
public static class ModService
{
    public static readonly string ModsDirectory = Path.Combine(AppContext.BaseDirectory, "Data", "Mods");

    /// <summary>At start: scans the mods folder (created if missing). A broken mod never stops the game.</summary>
    public static void LoadAtStartup()
    {
        try
        {
            Directory.CreateDirectory(ModsDirectory);
            ModLoader.Load(ModsDirectory);
        }
        catch (Exception ex) { CrashLogService.Write("Loading mods", ex); }
    }

    /// <summary>Turns a mod on or off (saved in its mod.json, as Myria.Wpf does) and rescans the folder.
    /// Game data picks it up the next time an offline game is loaded.</summary>
    public static void SetEnabled(LoadedMod mod, bool enabled)
    {
        string path = Path.Combine(mod.Directory, "mod.json");
        var manifest = (File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject : null) ?? new JsonObject();
        string key = manifest.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, "enabled", StringComparison.OrdinalIgnoreCase)) ?? "enabled";
        manifest[key] = enabled;
        Myria.Lib.Core.Utils.AtomicFile.WriteAllText(path, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        ModLoader.Load(Path.GetDirectoryName(mod.Directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? ModsDirectory);
    }

    /// <summary>A mod's blocking problems (warnings not marked optional), as Myria.Wpf shows them.</summary>
    public static IEnumerable<string> Problems(LoadedMod mod)
        => mod.Warnings.Where(w => !w.StartsWith("[Optional]", StringComparison.OrdinalIgnoreCase));
}
