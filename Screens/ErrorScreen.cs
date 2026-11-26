using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Myria.Mono.Services;
using Myria.Mono.UI;

namespace Myria.Mono.Screens;

/// <summary>
/// FG8 — mirrors Wpf's Window_AppError: shown when Game1 catches an exception from
/// ScreenManager.Update/Draw so the process doesn't just crash to desktop. Deliberately does not
/// go through WorldDataService.Localize for its own text — if the crash is in the locale/game-data
/// loading path itself, this screen still needs to render using only Assets/Gfx/Theme, which have
/// no dependency on that state.
/// </summary>
public class ErrorScreen : Screen
{
    private readonly string   _step;
    private readonly string   _logPath;
    private          string[] _lines = [];

    private int _sw, _sh;
    private const int PanW = 720;
    private int _panH;
    private int _px, _py;
    private const int LineH = 18;
    private const int ListTop = 96;
    private int MaxVisible => Math.Max(1, (_panH - 140 - ListTop) / LineH);

    private int _scroll;
    private MouseState    _prevMouse;
    private KeyboardState _prevKb;

    public ErrorScreen(string step, Exception ex)
    {
        _step    = step;
        _logPath = CrashLogService.Write(step, ex);
        _lines   = WrapText(ex.ToString(), 96);
    }

    public override void LoadContent()
    {
        Reposition();
    }

    public override void OnEnter()
    {
        Reposition();
        Game1.Instance.IsMouseVisible = true;
        _prevMouse = Mouse.GetState();
    }

    private void Reposition()
    {
        var vp = ScreenManager.Instance.GraphicsDevice.Viewport;
        _sw = vp.Width;
        _sh = vp.Height;
        _panH = Math.Min(_sh - 60, 560);
        _px = (_sw - PanW) / 2;
        _py = (_sh - _panH) / 2;
    }

    public override void Update(GameTime gt)
    {
        var kb = Keyboard.GetState();
        var ms = Mouse.GetState();

        int wheel = ms.ScrollWheelValue - _prevMouse.ScrollWheelValue;
        if (wheel != 0)
            _scroll = Math.Clamp(_scroll - wheel / 120, 0, Math.Max(0, _lines.Length - MaxVisible));
        if (WasKeyJustPressed(kb, Keys.PageDown)) _scroll = Math.Min(_scroll + MaxVisible, Math.Max(0, _lines.Length - MaxVisible));
        if (WasKeyJustPressed(kb, Keys.PageUp))   _scroll = Math.Max(_scroll - MaxVisible, 0);

        bool clicked = ms.LeftButton == ButtonState.Released && _prevMouse.LeftButton == ButtonState.Pressed;
        if (clicked)
        {
            if (MainMenuRect().Contains(ms.Position))
            {
                Game1.Instance.ResetCrashGuard();
                ScreenManager.Instance.NavigateReplace(new MainMenuScreen());
            }
            else if (QuitRect().Contains(ms.Position))
            {
                Environment.Exit(1);
            }
        }

        _prevMouse = ms;
        _prevKb    = kb;
    }

    public override void Draw(SpriteBatch sb)
    {
        ScreenManager.Instance.GraphicsDevice.Clear(Theme.Background);
        sb.Begin();

        Gfx.Rect(sb, _px, _py, PanW, _panH, Theme.PanelBg);
        Gfx.Border(sb, new Rectangle(_px, _py, PanW, _panH), Theme.Error, 2);

        const string title = "An Error Occurred";
        var tSz = Assets.FontMedium.MeasureString(title);
        Gfx.Text(sb, Assets.FontMedium, title, new Vector2(_px + (PanW - tSz.X) / 2f, _py + 14), Theme.Error);

        Gfx.Text(sb, Assets.FontSmall, $"Step: {_step}", new Vector2(_px + 20, _py + 52), Theme.Foreground);
        Gfx.Rect(sb, _px + 20, _py + 78, PanW - 40, 1, Theme.Gold * 0.3f);

        for (int i = 0; i < MaxVisible && i + _scroll < _lines.Length; i++)
        {
            Gfx.Text(sb, Assets.FontSmall, _lines[i + _scroll],
                new Vector2(_px + 20, _py + ListTop + i * LineH), Theme.ForegroundDim);
        }

        if (_lines.Length > MaxVisible)
        {
            string sc = $"{_scroll + 1}-{Math.Min(_scroll + MaxVisible, _lines.Length)}/{_lines.Length}  (PgUp/PgDn or scroll)";
            Gfx.Text(sb, Assets.FontSmall, sc, new Vector2(_px + 20, _py + ListTop - 18), Theme.ForegroundDim * 0.7f);
        }

        int by = _py + _panH - 92;
        Gfx.Rect(sb, _px + 20, by, PanW - 40, 1, Theme.Gold * 0.3f);
        string logMsg = _logPath.Length > 0 ? $"Crash log saved to: {_logPath}" : "Could not write a crash log file.";
        Gfx.Text(sb, Assets.FontSmall, logMsg, new Vector2(_px + 20, by + 8), Theme.ForegroundDim);

        DrawButton(sb, MainMenuRect(), "Main Menu");
        DrawButton(sb, QuitRect(),     "Quit");

        sb.End();
    }

    private void DrawButton(SpriteBatch sb, Rectangle r, string label)
    {
        bool ov = r.Contains(Mouse.GetState().Position);
        Gfx.Rect(sb, r, ov ? Theme.NavHover : Theme.PanelDark);
        Gfx.Border(sb, r, Theme.Gold * (ov ? 0.9f : 0.5f));
        Gfx.TextCentered(sb, Assets.FontNormal, label, r, ov ? Theme.GoldSoft : Theme.Foreground);
    }

    private Rectangle MainMenuRect() => new(_px + 24,          _py + _panH - 66, 220, 48);
    private Rectangle QuitRect()     => new(_px + PanW - 244,  _py + _panH - 66, 220, 48);

    private bool WasKeyJustPressed(KeyboardState cur, Keys key) => cur.IsKeyDown(key) && !_prevKb.IsKeyDown(key);

    /// <summary>Splits on existing newlines first (stack traces already have real line breaks),
    /// then hard-wraps each to maxChars so a long "at Namespace.Type.Method(...)" line doesn't
    /// run off the panel.</summary>
    private static string[] WrapText(string text, int maxChars)
    {
        var result = new List<string>();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw;
            if (line.Length == 0) { result.Add(""); continue; }
            while (line.Length > maxChars)
            {
                result.Add(line[..maxChars]);
                line = line[maxChars..];
            }
            result.Add(line);
        }
        return [.. result];
    }
}
