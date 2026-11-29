using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Myria.Lib.Core.Systems.Mods;
using Myria.Mono.Services;
using Myria.Mono.UI;

namespace Myria.Mono.Screens;

/// <summary>
/// The mods list (FG6): every mod in Data/Mods with its version, whether it changes gameplay data
/// (offline only) or only visuals (everywhere), its problems, and an on/off switch. Opens the folder
/// to add mods. Turning mods on or off takes effect the next time an offline game is loaded; visual
/// changes (languages) right away when leaving this screen.
/// </summary>
public sealed class ModsScreen : Screen
{
    private const int PanW = 680, PanH = 560, RowH = 46, ListTop = 92, ListBottom = PanH - 84;
    private int _sw, _sh, _px, _py, _scroll;
    private bool _changed;
    private MouseState _prevMouse;
    private KeyboardState _prevKb;

    private int MaxVisible => Math.Max(1, (ListBottom - ListTop) / RowH);

    public override void LoadContent() => Reposition();

    public override void OnEnter()
    {
        Reposition();
        Game1.Instance.IsMouseVisible = true;
        _prevMouse = Mouse.GetState();
        _prevKb = Keyboard.GetState();
    }

    private void Reposition()
    {
        var vp = ScreenManager.Instance.GraphicsDevice.Viewport;
        _sw = vp.Width; _sh = vp.Height;
        _px = (_sw - PanW) / 2; _py = (_sh - PanH) / 2;
    }

    private static IReadOnlyList<LoadedMod> Mods => ModLoader.AllMods;

    public override void Update(GameTime gameTime)
    {
        var ms = Mouse.GetState();
        var kb = Keyboard.GetState();
        if (kb.IsKeyDown(Keys.Escape) && !_prevKb.IsKeyDown(Keys.Escape)) { Leave(); _prevKb = kb; return; }

        int wheel = ms.ScrollWheelValue - _prevMouse.ScrollWheelValue;
        if (wheel != 0) _scroll = Math.Clamp(_scroll - Math.Sign(wheel), 0, Math.Max(0, Mods.Count - MaxVisible));

        if (ms.LeftButton == ButtonState.Released && _prevMouse.LeftButton == ButtonState.Pressed)
        {
            var pos = ms.Position;
            for (int i = 0; i < MaxVisible && _scroll + i < Mods.Count; i++)
                if (ToggleRect(i).Contains(pos))
                {
                    var mod = Mods[_scroll + i];
                    try { ModService.SetEnabled(mod, !mod.IsEnabled); _changed = true; }
                    catch (Exception ex) { CrashLogService.Write("Toggling a mod", ex); }
                    break;
                }
            if (FolderRect().Contains(pos))
                try { Process.Start(new ProcessStartInfo { FileName = ModService.ModsDirectory, UseShellExecute = true }); }
                catch (Exception ex) { CrashLogService.Write("Opening the mods folder", ex); }
            if (BackRect().Contains(pos)) Leave();
        }
        _prevMouse = ms;
        _prevKb = kb;
    }

    private void Leave()
    {
        // Language mods show at once; gameplay data reloads with the next offline game.
        if (_changed) WorldDataService.ReloadLocale(SettingsService.Current.Language);
        ScreenManager.Instance.GoBack();
    }

    public override void Draw(SpriteBatch sb)
    {
        ScreenManager.Instance.GraphicsDevice.Clear(Theme.Background);
        var mouse = Mouse.GetState().Position;
        Gfx.Rect(sb, _px, _py, PanW, PanH, Theme.PanelBg);
        Gfx.Border(sb, new Rectangle(_px, _py, PanW, PanH), Theme.Gold);
        string title = L("mono.mods.title");
        var tSz = Assets.FontMedium.MeasureString(title);
        Gfx.Text(sb, Assets.FontMedium, title, new Vector2(_px + (PanW - tSz.X) / 2f, _py + 12), Theme.GoldSoft);
        Gfx.Text(sb, Assets.FontSmall, L("mono.mods.offline_only"), new Vector2(_px + 24, _py + 58), Theme.ForegroundDim);

        if (Mods.Count == 0)
            Gfx.Text(sb, Assets.FontNormal, L("mono.mods.none"), new Vector2(_px + 24, _py + ListTop + 10), Theme.ForegroundDim);
        for (int i = 0; i < MaxVisible && _scroll + i < Mods.Count; i++)
        {
            var mod = Mods[_scroll + i];
            int y = _py + ListTop + i * RowH;
            string name = $"{mod.Manifest.Name}  {mod.Manifest.Version}";
            Gfx.Text(sb, Assets.FontNormal, Assets.SafeString(name), new Vector2(_px + 24, y + 2),
                     mod.IsEnabled ? Theme.Foreground : Theme.ForegroundDim);
            var problems = ModService.Problems(mod).ToList();
            string sub = problems.Count > 0 ? LF("mono.mods.problems", problems[0])
                       : L(mod.IsVisualOnly ? "mono.mods.visual" : "mono.mods.gameplay");
            Gfx.Text(sb, Assets.FontSmall, Assets.SafeString(sub), new Vector2(_px + 24, y + 24),
                     problems.Count > 0 ? Theme.Error : Theme.ForegroundDim);

            var t = ToggleRect(i);
            Gfx.Rect(sb, t, t.Contains(mouse) ? Theme.NavHover : Theme.PanelDark);
            Gfx.Border(sb, t, Theme.Gold * 0.6f);
            Gfx.TextCentered(sb, Assets.FontSmall, L(mod.IsEnabled ? "mono.mods.on" : "mono.mods.off"), t,
                             mod.IsEnabled ? new Color(120, 225, 120) : Theme.ForegroundDim);
        }

        Gfx.Rect(sb, _px + 20, _py + PanH - 84, PanW - 40, 1, Theme.Gold * 0.3f);
        Button(sb, FolderRect(), L("mono.mods.open_folder"), mouse);
        Button(sb, BackRect(), L("mono.settings.back"), mouse);
    }

    private static void Button(SpriteBatch sb, Rectangle r, string label, Point mouse)
    {
        Gfx.Rect(sb, r, r.Contains(mouse) ? Theme.NavHover : Theme.PanelDark);
        Gfx.Border(sb, r, Theme.Gold);
        Gfx.TextCentered(sb, Assets.FontNormal, Assets.SafeString(label), r, Theme.GoldSoft);
    }

    private Rectangle ToggleRect(int row) => new(_px + PanW - 134, _py + ListTop + row * RowH + 8, 110, 30);
    private Rectangle FolderRect() => new(_px + 24, _py + PanH - 66, 240, 48);
    private Rectangle BackRect() => new(_px + PanW - 264, _py + PanH - 66, 240, 48);

    private static string L(string key) => WorldDataService.Localize(key);
    private static string LF(string key, params object[] args) => WorldDataService.LocalizeFormat(key, args);
}
