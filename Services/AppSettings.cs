namespace Myria.Mono.Services;

public class AppSettings
{
    public bool Fullscreen      { get; set; } = false;
    public int  ResolutionIndex { get; set; } = 0;
    public MonoKeybindings Keybindings { get; set; } = new();

    /// <summary>"en" or "de". See WorldDataService.Load/ReloadLocale.</summary>
    public string Language { get; set; } = "en";

    /// <summary>0..1 master volume multiplier applied on top of every AudioService.Play() call.</summary>
    public float MasterVolume { get; set; } = 1f;
    public bool  Muted        { get; set; } = false;
    /// <summary>0..1 music volume, on top of the master volume.</summary>
    public float MusicVolume  { get; set; } = 0.8f;

    /// <summary>Auth server address as the player typed it on the login screen. Empty = the
    /// official server (ServerApiService.DefaultAuthBaseUrl). Resolved via
    /// ServerApiService.ResolveAuthBaseUrl.</summary>
    public string ServerAddress { get; set; } = "";

    /// <summary>Last successfully used login name, prefilled on the login screen. Never the password.</summary>
    public string LastUsername { get; set; } = "";

    /// <summary>Id of the realm last joined (SV3), preselected on the realm screen.</summary>
    public string LastRealmId { get; set; } = "";

    /// <summary>The quest each character shows in the HUD tracker: "realm id/name" (or
    /// "offline/name") to quest id.</summary>
    public Dictionary<string, string> TrackedQuests { get; set; } = new();

    /// <summary>Each character's hotbar, under the same key as <see cref="TrackedQuests"/>.</summary>
    public Dictionary<string, Myria.Mono.UI.HotbarLayout> Hotbars { get; set; } = new();

    public static readonly (int W, int H, string Label)[] Resolutions =
    {
        (1280,  720, "1280 × 720   (HD)"),
        (1600,  900, "1600 × 900   (HD+)"),
        (1920, 1080, "1920 × 1080  (Full HD)"),
        (2560, 1440, "2560 × 1440  (2K)"),
    };

    public (int W, int H, string Label) CurrentResolution =>
        Resolutions[Math.Clamp(ResolutionIndex, 0, Resolutions.Length - 1)];
}
