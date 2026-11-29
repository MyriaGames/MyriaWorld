using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Mono.Screens;
using Myria.Mono.Services;
using Myria.Mono.UI;

namespace Myria.Mono;

public class Game1 : Game
{
    public static Game1 Instance { get; private set; } = null!;

    /// <summary>Exposed so SettingsService can change resolution / fullscreen.</summary>
    public static GraphicsDeviceManager Display { get; private set; } = null!;

    private SpriteBatch _spriteBatch = null!;
    private ScreenManager _screenManager = null!;

    // FG8: once a crash has been caught and handed to ErrorScreen, stop re-wrapping
    // Update/Draw in try/catch — a second exception (e.g. a bug in ErrorScreen itself) should
    // propagate out to Program.cs's fallback rather than looping back into HandleCrash.
    private bool _handledCrash;

    public Game1()
    {
        Instance = this;
        Display  = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth  = 1280,
            PreferredBackBufferHeight = 720,
        };
        Content.RootDirectory    = "Content";
        IsMouseVisible           = true;
        Window.Title             = "Myria";
        Window.AllowUserResizing = true;
    }

    protected override void Initialize()
    {
        // Apply saved display settings before the first frame
        SettingsService.Load();
        SettingsService.Apply();

        // UI-chrome locale strings must be available before MainMenuScreen draws its first
        // frame — this only reads the small Data/locales/{lang}.json files, not the full
        // (and much heavier) game-data set WorldDataService.Load() loads later.
        Myria.Mono.Services.ModService.LoadAtStartup();   // FG6: before any locale or data is read
        WorldDataService.ReloadLocale(SettingsService.Current.Language);

        AudioService.SetVolume(SettingsService.Current.MasterVolume, SettingsService.Current.Muted);
        MusicPlayer.Volume = SettingsService.Current.MusicVolume;

        ServerApiService.AuthBaseUrl = ServerApiService.ResolveAuthBaseUrl(SettingsService.Current.ServerAddress);

        _screenManager = new ScreenManager(GraphicsDevice, Content, Window);
        Window.TextInput += (_, e) => _screenManager.OnTextInput(e.Character);
        // Closing the window mid-game (X button / Alt+F4) — lets WorldScreen autosave.
        Exiting += (_, _) => _screenManager.OnAppExiting();
        base.Initialize();
    }

    protected override void LoadContent()
    {
        _spriteBatch = new SpriteBatch(GraphicsDevice);
        Assets.Load(GraphicsDevice, Content);
        AudioService.Init();
        // FG7: a release build first checks for a newer client; the update screen then opens the menu.
        _screenManager.NavigateReplace(Myria.Mono.Services.Update.UpdateService.Enabled ? new UpdateScreen() : new MainMenuScreen());
    }

    protected override void Update(GameTime gameTime)
    {
        if (_handledCrash) { _screenManager.Update(gameTime); base.Update(gameTime); return; }
        try { _screenManager.Update(gameTime); }
        catch (Exception ex) { HandleCrash("Update", ex); }
        // Music: the world picks its own (town, field, battle…); every other screen is the menu.
        if (_screenManager.Current is not WorldScreen) MusicPlayer.SetContext("menu");
        MusicPlayer.Update((float)gameTime.ElapsedGameTime.TotalSeconds);
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        if (_handledCrash) { _screenManager.Draw(_spriteBatch); base.Draw(gameTime); return; }
        try { _screenManager.Draw(_spriteBatch); }
        catch (Exception ex) { HandleCrash("Draw", ex); }
        base.Draw(gameTime);
    }

    /// <summary>
    /// FG8 runtime error path (mirrors Wpf's Window_AppError): logs the exception, then swaps in
    /// ErrorScreen instead of letting it propagate and crash the process. Program.cs's try/catch
    /// around Run() is the remaining fallback for anything before this loop starts (Initialize/
    /// LoadContent) or a double-fault inside ErrorScreen itself.
    /// </summary>
    private void HandleCrash(string step, Exception ex)
    {
        _handledCrash = true;

        // A crash mid-Draw can leave the shared SpriteBatch in a "Begin() called, End() never
        // reached" state; the next Draw() call (for ErrorScreen) would then throw on its own
        // Begin() call. Best-effort reset — harmless if it wasn't actually left open.
        try { _spriteBatch.End(); } catch { /* wasn't begun, or already ended */ }

        _screenManager.NavigateReplace(new ErrorScreen(step, ex));
    }

    /// <summary>Called by ErrorScreen's "Main Menu" recovery button so a later crash is caught again.</summary>
    public void ResetCrashGuard() => _handledCrash = false;

    /// <summary>True from a caught runtime crash until the player recovers via ErrorScreen.
    /// Game state may be half-updated then, so it must not be saved.</summary>
    public bool IsInCrashState => _handledCrash;
}
