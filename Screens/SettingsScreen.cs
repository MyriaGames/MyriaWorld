using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Myria.Mono.Services;
using Myria.Mono.UI;

namespace Myria.Mono.Screens;

/// <summary>SC3 — Display, keybindings entry point, and language settings, with persist + apply.</summary>
public class SettingsScreen : Screen
{
    // ── Layout ────────────────────────────────────────────────────────────────
    private int _sw, _sh;
    private const int PanW = 580, PanH = 690;
    private int _px, _py;

    // ── Working copy of settings (committed on Apply) ─────────────────────────
    private bool   _fullscreen;
    private int    _resIdx;
    private string _language = "en";
    private float  _masterVolume = 1f;
    private float  _musicVolume = 0.8f;
    private bool   _muted;

    // ── Feedback flash ────────────────────────────────────────────────────────
    private float  _appliedTimer;
    private const float AppliedTime = 2f;

    // ── Input ─────────────────────────────────────────────────────────────────
    private MouseState    _prevMouse;
    private KeyboardState _prevKb;

    // ── Row helper geometry ────────────────────────────────────────────────────
    private const int RowH  = 52;
    private const int RowGap = 8;

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    public override void LoadContent()
    {
        Reposition();
        // Clone current settings into working copy
        _fullscreen   = SettingsService.Current.Fullscreen;
        _resIdx       = SettingsService.Current.ResolutionIndex;
        _language     = SettingsService.Current.Language;
        _masterVolume = SettingsService.Current.MasterVolume;
        _musicVolume  = SettingsService.Current.MusicVolume;
        _muted        = SettingsService.Current.Muted;
    }

    public override void OnEnter()
    {
        Reposition();
        Game1.Instance.IsMouseVisible = true;
        _prevMouse    = Mouse.GetState();
        _language     = SettingsService.Current.Language;
        _masterVolume = SettingsService.Current.MasterVolume;
        _musicVolume  = SettingsService.Current.MusicVolume;
        _muted        = SettingsService.Current.Muted;
    }

    private void Reposition()
    {
        var vp = ScreenManager.Instance.GraphicsDevice.Viewport;
        _sw = vp.Width;
        _sh = vp.Height;
        _px = (_sw - PanW) / 2;
        _py = (_sh - PanH) / 2;
    }

    // ── Update ────────────────────────────────────────────────────────────────

    public override void Update(GameTime gt)
    {
        float dt = (float)gt.ElapsedGameTime.TotalSeconds;
        var kb = Keyboard.GetState();
        var ms = Mouse.GetState();

        if (_appliedTimer > 0f) _appliedTimer -= dt;

        if (WasKeyJustPressed(kb, Keys.Escape)) { ScreenManager.Instance.GoBack(); _prevKb = kb; return; }

        bool clicked = ms.LeftButton == ButtonState.Released
                    && _prevMouse.LeftButton == ButtonState.Pressed;

        if (clicked)
        {
            var pos = ms.Position;

            // Fullscreen toggle
            if (FullscreenToggleRect().Contains(pos))
                _fullscreen = !_fullscreen;

            // Resolution arrows
            if (ResLeftRect().Contains(pos))
                _resIdx = Math.Max(0, _resIdx - 1);
            if (ResRightRect().Contains(pos))
                _resIdx = Math.Min(AppSettings.Resolutions.Length - 1, _resIdx + 1);

            // Keybindings
            if (KeybindingsRect().Contains(pos))
                ScreenManager.Instance.Navigate(new KeybindingsScreen());
            if (ModsRect().Contains(pos))
                ScreenManager.Instance.Navigate(new ModsScreen());

            // Language toggle (English <-> Deutsch)
            if (LanguageToggleRect().Contains(pos))
                _language = _language == "de" ? "en" : "de";

            // Volume arrows (10% steps)
            if (VolumeLeftRect().Contains(pos))
                _masterVolume = MathF.Round(Math.Max(0f, _masterVolume - 0.1f), 2);
            if (VolumeRightRect().Contains(pos))
                _masterVolume = MathF.Round(Math.Min(1f, _masterVolume + 0.1f), 2);
            if (MusicLeftRect().Contains(pos))
                _musicVolume = MathF.Round(Math.Max(0f, _musicVolume - 0.1f), 2);
            if (MusicRightRect().Contains(pos))
                _musicVolume = MathF.Round(Math.Min(1f, _musicVolume + 0.1f), 2);

            // Mute toggle
            if (MuteToggleRect().Contains(pos))
                _muted = !_muted;

            // Apply button
            if (ApplyRect().Contains(pos))
                ApplySettings();

            // Back button
            if (BackRect().Contains(pos))
                ScreenManager.Instance.GoBack();
        }

        _prevMouse = ms;
        _prevKb    = kb;
    }

    // ── Draw ──────────────────────────────────────────────────────────────────

    public override void Draw(SpriteBatch sb)
    {
        ScreenManager.Instance.GraphicsDevice.Clear(Theme.Background);
        sb.Begin();

        // Panel
        Gfx.Rect(sb, _px, _py, PanW, PanH, Theme.PanelBg);
        Gfx.Border(sb, new Rectangle(_px, _py, PanW, PanH), Theme.Gold);

        // Title
        string title = WorldDataService.Localize("mono.settings.title");
        var tSz = Assets.FontMedium.MeasureString(title);
        Gfx.Text(sb, Assets.FontMedium, title,
            new Vector2(_px + (PanW - tSz.X) / 2f, _py + 12), Theme.GoldSoft);

        int cy = _py + 58;

        // ── Display section ───────────────────────────────────────────────────
        DrawSectionHeader(sb, WorldDataService.Localize("mono.settings.section.display"), cy);
        cy += 24;

        // Fullscreen row
        DrawRowLabel(sb, WorldDataService.Localize("mono.settings.fullscreen"), cy);
        var ftR = FullscreenToggleRect();
        Gfx.Rect(sb, ftR, _fullscreen ? Theme.BlueActive : Theme.PanelDark);
        Gfx.Border(sb, ftR, Theme.Gold * 0.7f);
        Gfx.TextCentered(sb, Assets.FontNormal,
            WorldDataService.Localize(_fullscreen ? "mono.settings.on" : "mono.settings.off"), ftR,
            _fullscreen ? Theme.GoldSoft : Theme.ForegroundDim);
        cy += RowH + RowGap;

        // Resolution row
        DrawRowLabel(sb, WorldDataService.Localize("mono.settings.resolution"), cy);
        var (_, _, label) = AppSettings.Resolutions[_resIdx];
        DrawArrowButton(sb, ResLeftRect(),  "<", _resIdx > 0);
        DrawArrowButton(sb, ResRightRect(), ">", _resIdx < AppSettings.Resolutions.Length - 1);
        var lSz = Assets.FontNormal.MeasureString(label);
        Gfx.Text(sb, Assets.FontNormal, label,
            new Vector2(_px + 190 + (240 - lSz.X) / 2f, cy + (RowH - lSz.Y) / 2f),
            Theme.Foreground);
        cy += RowH + RowGap + 12;

        // ── Controls section ─────────────────────────────────────────────────
        DrawSectionHeader(sb, WorldDataService.Localize("mono.settings.section.controls"), cy);
        cy += 24;
        DrawRowLabel(sb, WorldDataService.Localize("mono.settings.keybindings"), cy);
        DrawActionButton(sb, KeybindingsRect(), WorldDataService.Localize("mono.settings.configure"), active: true);
        DrawActionButton(sb, ModsRect(), WorldDataService.Localize("mono.settings.mods"), active: true);
        cy += RowH + RowGap + 12;

        // ── Language section ─────────────────────────────────────────────────
        DrawSectionHeader(sb, WorldDataService.Localize("mono.settings.section.language"), cy);
        cy += 24;
        var langR = LanguageToggleRect();
        Gfx.Rect(sb, langR, Theme.PanelDark);
        Gfx.Border(sb, langR, Theme.Gold * 0.7f);
        // Language names are shown in their own language regardless of the active UI language.
        Gfx.TextCentered(sb, Assets.FontNormal, _language == "de" ? "Deutsch" : "English", langR, Theme.Foreground);
        cy += RowH + RowGap + 12;

        // ── Audio section ────────────────────────────────────────────────────
        DrawSectionHeader(sb, WorldDataService.Localize("mono.settings.section.audio"), cy);
        cy += 24;

        // Master volume row
        DrawRowLabel(sb, WorldDataService.Localize("mono.settings.master_volume"), cy);
        DrawArrowButton(sb, VolumeLeftRect(),  "<", _masterVolume > 0f);
        DrawArrowButton(sb, VolumeRightRect(), ">", _masterVolume < 1f);
        string volLabel = $"{(int)MathF.Round(_masterVolume * 100)}%";
        var vSz = Assets.FontNormal.MeasureString(volLabel);
        Gfx.Text(sb, Assets.FontNormal, volLabel,
            new Vector2(_px + 190 + (240 - vSz.X) / 2f, cy + (RowH - vSz.Y) / 2f),
            Theme.Foreground);
        cy += RowH + RowGap;

        // Music volume row
        DrawRowLabel(sb, WorldDataService.Localize("mono.settings.music_volume"), cy);
        DrawArrowButton(sb, MusicLeftRect(),  "<", _musicVolume > 0f);
        DrawArrowButton(sb, MusicRightRect(), ">", _musicVolume < 1f);
        string musLabel = $"{(int)MathF.Round(_musicVolume * 100)}%";
        var mvSz = Assets.FontNormal.MeasureString(musLabel);
        Gfx.Text(sb, Assets.FontNormal, musLabel,
            new Vector2(_px + 190 + (240 - mvSz.X) / 2f, cy + (RowH - mvSz.Y) / 2f),
            Theme.Foreground);
        cy += RowH + RowGap;

        // Mute row
        DrawRowLabel(sb, WorldDataService.Localize("mono.settings.mute"), cy);
        var muteR = MuteToggleRect();
        Gfx.Rect(sb, muteR, _muted ? Theme.BlueActive : Theme.PanelDark);
        Gfx.Border(sb, muteR, Theme.Gold * 0.7f);
        Gfx.TextCentered(sb, Assets.FontNormal,
            WorldDataService.Localize(_muted ? "mono.settings.on" : "mono.settings.off"), muteR,
            _muted ? Theme.GoldSoft : Theme.ForegroundDim);
        cy += RowH + RowGap;

        // ── Bottom buttons ────────────────────────────────────────────────────
        Gfx.Rect(sb, _px + 20, _py + PanH - 80, PanW - 40, 1, Theme.Gold * 0.3f);
        DrawActionButton(sb, ApplyRect(), WorldDataService.Localize("mono.settings.apply"), active: true);
        DrawActionButton(sb, BackRect(),  WorldDataService.Localize("mono.settings.back"),  active: true);

        // "Applied!" flash
        if (_appliedTimer > 0f)
        {
            float alpha = MathHelper.Clamp(_appliedTimer, 0f, 1f);
            string msg = WorldDataService.Localize("mono.settings.applied");
            var mSz = Assets.FontNormal.MeasureString(msg);
            Gfx.Text(sb, Assets.FontNormal, msg,
                new Vector2(_px + (PanW - mSz.X) / 2f, _py + PanH - 90),
                new Color(100, 200, 100) * alpha);
        }

        // ESC hint
        Gfx.Text(sb, Assets.FontSmall, WorldDataService.Localize("mono.settings.esc_hint"),
            new Vector2(_px + 14, _py + PanH - 20), Theme.ForegroundDim);

        sb.End();
    }

    // ── Draw helpers ──────────────────────────────────────────────────────────

    private void DrawSectionHeader(SpriteBatch sb, string text, int y)
    {
        Gfx.Text(sb, Assets.FontSmall, text, new Vector2(_px + 24, y), Theme.ForegroundDim);
        Gfx.Rect(sb, _px + 24, y + 16, PanW - 48, 1, Theme.Gold * 0.25f);
    }

    private void DrawRowLabel(SpriteBatch sb, string text, int y)
    {
        var sz = Assets.FontNormal.MeasureString(text);
        Gfx.Text(sb, Assets.FontNormal, text,
            new Vector2(_px + 24, y + (RowH - sz.Y) / 2f), Theme.Foreground);
    }

    private static void DrawArrowButton(SpriteBatch sb, Rectangle r, string arrow, bool enabled)
    {
        float a = enabled ? 1f : 0.25f;
        Gfx.Rect(sb, r, Theme.PanelDark * a);
        Gfx.Border(sb, r, Theme.Gold * a * 0.7f);
        Gfx.TextCentered(sb, Assets.FontNormal, arrow, r, Theme.GoldSoft * a);
    }

    private static void DrawActionButton(SpriteBatch sb, Rectangle r, string label, bool active)
    {
        float a = active ? 1f : 0.3f;
        Gfx.Rect(sb, r, Theme.PanelDark * a);
        Gfx.Border(sb, r, Theme.Gold * a);
        Gfx.TextCentered(sb, Assets.FontNormal, label, r, Theme.GoldSoft * a);
    }

    // ── Rectangle helpers ─────────────────────────────────────────────────────

    private int Row0Y => _py + 82;
    private int Row1Y => Row0Y + RowH + RowGap;
    private int Row2Y => Row1Y + RowH + RowGap + 12 + 24;
    private int Row3Y => Row2Y + RowH + RowGap + 12 + 24;
    private int AudioHeaderY => Row3Y + RowH + RowGap + 12;
    private int VolumeRowY   => AudioHeaderY + 24;
    private int MusicRowY    => VolumeRowY + RowH + RowGap;
    private int MuteRowY     => MusicRowY + RowH + RowGap;

    private Rectangle FullscreenToggleRect() =>
        new(_px + PanW - 110, Row0Y + (RowH - 36) / 2, 90, 36);

    private Rectangle ResLeftRect()  => new(_px + 186, Row1Y + (RowH - 36) / 2, 36, 36);
    private Rectangle ResRightRect() => new(_px + 430, Row1Y + (RowH - 36) / 2, 36, 36);

    private Rectangle ModsRect() =>
        new(_px + PanW - 300, Row2Y + (RowH - 36) / 2, 100, 36);

    private Rectangle KeybindingsRect() =>
        new(_px + PanW - 190, Row2Y + (RowH - 36) / 2, 166, 36);

    private Rectangle LanguageToggleRect() =>
        new(_px + PanW - 150, Row3Y + (RowH - 36) / 2, 126, 36);

    private Rectangle VolumeLeftRect()  => new(_px + 186, VolumeRowY + (RowH - 36) / 2, 36, 36);
    private Rectangle VolumeRightRect() => new(_px + 430, VolumeRowY + (RowH - 36) / 2, 36, 36);
    private Rectangle MusicLeftRect()   => new(_px + 186, MusicRowY + (RowH - 36) / 2, 36, 36);
    private Rectangle MusicRightRect()  => new(_px + 430, MusicRowY + (RowH - 36) / 2, 36, 36);

    private Rectangle MuteToggleRect() =>
        new(_px + PanW - 110, MuteRowY + (RowH - 36) / 2, 90, 36);

    private Rectangle ApplyRect() => new(_px + 24,          _py + PanH - 66, 240, 48);
    private Rectangle BackRect()  => new(_px + PanW - 264,  _py + PanH - 66, 240, 48);

    // ── Actions ───────────────────────────────────────────────────────────────

    private void ApplySettings()
    {
        SettingsService.Current.Fullscreen      = _fullscreen;
        SettingsService.Current.ResolutionIndex = _resIdx;
        bool languageChanged = SettingsService.Current.Language != _language;
        SettingsService.Current.Language        = _language;
        SettingsService.Current.MasterVolume    = _masterVolume;
        SettingsService.Current.Muted           = _muted;
        SettingsService.Current.MusicVolume     = _musicVolume;
        SettingsService.Save();
        SettingsService.Apply();
        if (languageChanged) WorldDataService.ReloadLocale(_language);
        AudioService.SetVolume(_masterVolume, _muted);
        MusicPlayer.Volume = _musicVolume;

        // Panel position changes after resolution flip — recompute
        Reposition();
        _appliedTimer = AppliedTime;
    }

    private bool WasKeyJustPressed(KeyboardState cur, Keys key)
        => cur.IsKeyDown(key) && !_prevKb.IsKeyDown(key);
}
