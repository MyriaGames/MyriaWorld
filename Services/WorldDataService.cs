using System.Text.Json;
using Myria.Lib.Core.Entities.Maps;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.NPCs;
using Myria.Lib.Core.Services;
using Myria.Lib.Core.Services.Manager;
using Myria.Lib.Core.Systems.Enums;

namespace Myria.Mono.Services;

/// <summary>
/// Owns the "load all game data" step for Myria.Mono.  Call <see cref="Load"/>
/// once on a background thread (see <c>LoadingScreen</c>), then call
/// <see cref="PrepareCharacter"/> on the main thread to wire skills to the player.
/// </summary>
public static class WorldDataService
{
    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static Dictionary<string, string> _locale = new();

    public static bool IsLoaded { get; private set; }

    /// <summary>Whether the loaded data is the online (unmodded) set: FG6, gameplay mods are offline only.</summary>
    public static bool LoadedOnline { get; private set; }

    // ── Initialization ────────────────────────────────────────────────────────

    /// <summary>
    /// Calls <see cref="GameService.InitializeGame()"/> (loads rooms, monsters,
    /// skills, and all other shared data) then loads the locale file for
    /// display-name resolution, in the language persisted in <see cref="SettingsService"/>
    /// (defaults to English).  Safe to run on a background thread.
    /// </summary>
    /// <param name="online">Online, gameplay mods are left out (the realm runs the world with its own
    /// data); offline they apply. Visual mods apply either way (FG6).</param>
    public static void Load(bool online = false)
    {
        Myria.Lib.Core.Systems.Mods.ModLoader.MultiplayerMode = online;
        GameService.InitializeGame();
        QuestManager.LoadQuests();

        ReloadLocale(SettingsService.Current.Language);

        IsLoaded = true;
        LoadedOnline = online;
    }

    /// <summary>Loads the data unless the right set (online or offline) is loaded already.</summary>
    public static void EnsureLoaded(bool online)
    {
        if (!IsLoaded || LoadedOnline != online) Load(online);
    }

    /// <summary>
    /// Reloads just the locale data for <paramref name="lang"/> ("en" or "de") without redoing
    /// the (expensive, and not language-dependent) game-data load — used when a player switches
    /// language from SettingsScreen after the game is already running.
    /// </summary>
    public static void ReloadLocale(string lang)
    {
        // Base strings (game data: items, rooms, NPCs, races, ...) are Myria.Lib.Core's own
        // locale files, linked into Data/locales/. Mono's UI strings (mono.*) live in
        // Data/locales/mono/ and are merged on top, the same way Wpf/Console add theirs.
        //
        // Shared Myria.Lib localization system: Npc.ToString() (NPC display names) and other
        // shared-lib code resolve their keys through it. Registering is idempotent, and
        // additions are re-applied on every Load, including language switches.
        Myria.Lib.Core.Systems.Localization.RegisterAdditionalLocaleDirectory(MonoLocaleDir);
        Myria.Lib.Core.Systems.Localization.Load(lang);

        // Mono's own lookup (WorldDataService.Localize/GetItemName): same base + additions.
        string file = lang == "de" ? "de.json" : "en.json";
        // Through the mod loader: language mods (visual, so online too) merge their keys in (FG6).
        static string Modded(string path) => Myria.Lib.Core.Systems.Mods.ModLoader.ResolvePath(path);
        var merged = ReadLocaleFile(Modded(Path.Combine("Data", "locales", file)))
                     ?? ReadLocaleFile(Modded(Path.Combine("Data", "locales", "en.json")))
                     ?? new Dictionary<string, string>();
        var additions = ReadLocaleFile(Modded(Path.Combine(MonoLocaleDir, file)))
                        ?? ReadLocaleFile(Modded(Path.Combine(MonoLocaleDir, "en.json")));
        if (additions != null)
            foreach (var kv in additions) merged[kv.Key] = kv.Value;
        _locale = merged;
    }

    /// <summary>Mono's UI-string additions (mono.*), merged over Lib's base locale.</summary>
    public static readonly string MonoLocaleDir = Path.Combine("Data", "locales", "mono");

    private static Dictionary<string, string>? ReadLocaleFile(string path)
    {
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path), _jsonOpts); }
        catch (JsonException) { return null; } // a broken file degrades to raw keys, not a crash
    }

    /// <summary>
    /// Populates the player's skill list from the loaded skill data.
    /// Must be called after <see cref="Load"/> completes and before
    /// entering <c>WorldScreen</c>.
    /// </summary>
    public static void PrepareCharacter(Character player)
        => Myria.Lib.Core.Services.Builder.SkillFactory.UpdateSkills(player);

    // ── Room queries ──────────────────────────────────────────────────────────

    public static Room? GetRoom(int roomId)
        => IsLoaded ? RoomService.GetRoomById(roomId) : null;

    public static string GetRoomName(Room room)
    {
        string raw = _locale.TryGetValue(room.Name, out var s) ? s : room.Name;
        return AsciiSafe(raw);
    }

    public static string GetItemName(Myria.Lib.Core.Entities.Items.Item item) => GetItemName(item.Name);

    /// <summary>An item's display name from its name key (what trade lines carry).</summary>
    public static string GetItemName(string nameKey)
    {
        if (_locale.TryGetValue(nameKey, out var s) && s.Length > 0) return AsciiSafe(s);
        string raw = nameKey.StartsWith("item.") ? nameKey[5..] : nameKey;
        return string.Join(" ", raw.Split('_').Select(w => w.Length > 0 ? char.ToUpper(w[0]) + w[1..] : w));
    }

    // Replace typographic characters that fall outside the SpriteFont's
    // character regions (ASCII 32-126 + Latin-1 160-255).
    public static string AsciiSafe(string s) => s
        .Replace('—', '-')   // em dash
        .Replace('–', '-')   // en dash
        .Replace('…', '.')   // horizontal ellipsis
        .Replace('‘', '\'')  // left single quote
        .Replace('’', '\'')  // right single quote
        .Replace('“', '"')   // left double quote
        .Replace('”', '"');  // right double quote

    /// <summary>Looks up a locale key and returns the translated string, or the key itself if not found.</summary>
    public static string Localize(string key)
    {
        string raw = _locale.TryGetValue(key, out var s) ? s : key;
        return AsciiSafe(raw);
    }

    /// <summary>Localize + string.Format — for keys whose value has {0}/{1} placeholders.</summary>
    public static string LocalizeFormat(string key, params object[] args)
        => string.Format(Localize(key), args);

    public static bool CanEnter(Character player, Room room)
        => !IsLoaded || RoomService.CanEnterRoom(room, player);

    public static string DeniedReason(Character player, Room room)
    {
        if (room.RequirementType == RoomRequirementType.Level)
            return $"Requires Level {room.AccessLevel}";
        if (room.RequirementType == RoomRequirementType.Quest)
            return "Requires quest completion";
        return "Access denied";
    }
}
