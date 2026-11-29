using System.Text.RegularExpressions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Myria.Mono.Services;
using Myria.Mono.UI;

namespace Myria.Mono.Screens;

/// <summary>
/// The credits: CREDITS.md (shipped next to the exe) shown as scrollable text, so players see who
/// made the art, sound and fonts (the skill icons are CC-BY: attribution is required). Headings,
/// table rows ("asset · author · licence") and paragraphs; links are written out. Esc or Back leaves.
/// </summary>
public class CreditsScreen : Screen
{
    private const int PanW = 900, Pad = 28;
    private int _sw, _sh, _px, _py, _panH;
    private int _scroll, _contentH;
    private List<(string Text, SpriteFont Font, Color Color, int Indent)> _lines = new();
    private MouseState _prevMouse;
    private KeyboardState _prevKb;

    public override void LoadContent() => Reposition();

    public override void OnEnter()
    {
        Reposition();
        Game1.Instance.IsMouseVisible = true;
        _prevMouse = Mouse.GetState();
        _prevKb = Keyboard.GetState();
        _scroll = 0;
        _lines = Layout(Load(), PanW - 2 * Pad);
        _contentH = _lines.Sum(l => l.Font.LineSpacing + (l.Font == Assets.FontNormal ? 6 : 1));
    }

    private void Reposition()
    {
        var vp = ScreenManager.Instance.GraphicsDevice.Viewport;
        _sw = vp.Width; _sh = vp.Height;
        _panH = _sh - 80;
        _px = (_sw - Math.Min(PanW, _sw - 40)) / 2;
        _py = 40;
    }

    private static string Load()
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "CREDITS.md");
            return File.Exists(path) ? File.ReadAllText(path) : "";
        }
        catch { return ""; }
    }

    private static readonly Regex Link = new(@"\[([^\]]+)\]\(([^)]+)\)", RegexOptions.Compiled);

    /// <summary>Markdown to plain text the way the credits need it (no markup, links written out).</summary>
    public static string Plain(string s)
    {
        s = Link.Replace(s, m => m.Groups[1].Value.Contains("://") || m.Groups[1].Value.Contains('.')
            ? m.Groups[1].Value : $"{m.Groups[1].Value} ({m.Groups[2].Value})");
        return Assets.SafeString(s.Replace("**", "").Replace("`", "").Trim());
    }

    private static List<(string, SpriteFont, Color, int)> Layout(string md, int width)
    {
        var result = new List<(string, SpriteFont, Color, int)>();
        var src = md.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < src.Length; i++)
        {
            string line = src[i].TrimEnd();
            if (line.Length == 0) { result.Add(("", Assets.FontSmall, Theme.Foreground, 0)); continue; }
            if (line.StartsWith("# "))  { result.Add((Plain(line[2..]), Assets.FontMedium, Theme.Gold, 0)); continue; }
            if (line.StartsWith("## ")) { result.Add((Plain(line[3..]), Assets.FontNormal, Theme.GoldSoft, 0)); continue; }
            if (line.StartsWith('|'))
            {
                bool separator = line.Replace("|", "").Replace("-", "").Replace(":", "").Trim().Length == 0;
                bool header = i + 1 < src.Length && src[i + 1].TrimStart().StartsWith("|-");
                if (separator || header) continue;
                var cells = line.Trim('|').Split('|').Select(c => Plain(c)).Where(c => c.Length > 0).ToList();
                if (cells.Count == 0) continue;
                foreach (var w in Wrap(cells[0], Assets.FontSmall, width - 10)) result.Add((w, Assets.FontSmall, Theme.Foreground, 10));
                foreach (var w in Wrap(string.Join("  ·  ", cells.Skip(1)), Assets.FontSmall, width - 30))
                    result.Add((w, Assets.FontSmall, Theme.ForegroundDim, 30));
                continue;
            }
            string text = Plain(line.TrimStart('-', ' '));
            int indent = line.TrimStart().StartsWith("- ") ? 14 : 0;
            foreach (var w in Wrap(text, Assets.FontSmall, width - indent)) result.Add((w, Assets.FontSmall, Theme.Foreground, indent));
        }
        return result;
    }

    private static IEnumerable<string> Wrap(string text, SpriteFont font, float width)
    {
        if (font.MeasureString(text).X <= width) { yield return text; yield break; }
        string line = "";
        foreach (var word in text.Split(' '))
        {
            string next = line.Length == 0 ? word : line + " " + word;
            if (font.MeasureString(next).X > width && line.Length > 0) { yield return line; line = word; }
            else line = next;
        }
        if (line.Length > 0) yield return line;
    }

    private Rectangle BackRect() => new(_px + Math.Min(PanW, _sw - 40) - 200, _py + _panH - 58, 176, 42);
    private int ViewTop => _py + 70;
    private int ViewH => _panH - 70 - 70;

    public override void Update(GameTime gt)
    {
        var kb = Keyboard.GetState();
        var ms = Mouse.GetState();
        int max = Math.Max(0, _contentH - ViewH);
        int wheel = ms.ScrollWheelValue - _prevMouse.ScrollWheelValue;
        if (wheel != 0) _scroll -= wheel / 2;
        if (kb.IsKeyDown(Keys.Down) || kb.IsKeyDown(Keys.S)) _scroll += 8;
        if (kb.IsKeyDown(Keys.Up) || kb.IsKeyDown(Keys.W)) _scroll -= 8;
        if (kb.IsKeyDown(Keys.PageDown) && !_prevKb.IsKeyDown(Keys.PageDown)) _scroll += ViewH - 40;
        if (kb.IsKeyDown(Keys.PageUp) && !_prevKb.IsKeyDown(Keys.PageUp)) _scroll -= ViewH - 40;
        _scroll = Math.Clamp(_scroll, 0, max);

        bool back = kb.IsKeyDown(Keys.Escape) && !_prevKb.IsKeyDown(Keys.Escape);
        if (ms.LeftButton == ButtonState.Released && _prevMouse.LeftButton == ButtonState.Pressed && BackRect().Contains(ms.Position))
            back = true;
        _prevMouse = ms; _prevKb = kb;
        if (back) ScreenManager.Instance.GoBack();
    }

    public override void Draw(SpriteBatch sb)
    {
        var gd = ScreenManager.Instance.GraphicsDevice;
        gd.Clear(Theme.Background);
        int w = Math.Min(PanW, _sw - 40);

        sb.Begin();
        Gfx.Rect(sb, _px, _py, w, _panH, Theme.PanelBg);
        Gfx.Border(sb, new Rectangle(_px, _py, w, _panH), Theme.Gold);
        string title = WorldDataService.Localize("mono.credits.title");
        var tSz = Assets.FontMedium.MeasureString(title);
        Gfx.Text(sb, Assets.FontMedium, title, new Vector2(_px + (w - tSz.X) / 2f, _py + 18), Theme.Gold);
        Gfx.Rect(sb, _px + 20, ViewTop - 8, w - 40, 1, Theme.Gold * 0.4f);
        sb.End();

        // The text, clipped to the view.
        var oldScissor = gd.ScissorRectangle;
        gd.ScissorRectangle = new Rectangle(_px + 4, ViewTop, w - 8, ViewH);
        sb.Begin(rasterizerState: new RasterizerState { ScissorTestEnable = true });
        float y = ViewTop - _scroll;
        if (_lines.Count == 0)
            Gfx.Text(sb, Assets.FontNormal, WorldDataService.Localize("mono.credits.missing"), new Vector2(_px + Pad, y), Theme.ForegroundDim);
        foreach (var (text, font, color, indent) in _lines)
        {
            int h = font.LineSpacing + (font == Assets.FontNormal ? 6 : 1);
            if (y + h >= ViewTop && y <= ViewTop + ViewH && text.Length > 0)
                Gfx.Text(sb, font, text, new Vector2(_px + Pad + indent, y + (font == Assets.FontNormal ? 4 : 0)), color);
            y += h;
        }
        sb.End();
        gd.ScissorRectangle = oldScissor;

        sb.Begin();
        var back = BackRect();
        bool hover = back.Contains(Mouse.GetState().Position);
        Gfx.Rect(sb, back, hover ? Theme.BlueActive : Theme.PanelDark);
        Gfx.Border(sb, back, Theme.Gold);
        Gfx.TextCentered(sb, Assets.FontNormal, WorldDataService.Localize("mono.settings.back"), back, Theme.GoldSoft);
        Gfx.Text(sb, Assets.FontSmall, WorldDataService.Localize("mono.credits.hint"), new Vector2(_px + Pad, back.Y + 12), Theme.ForegroundDim);
        sb.End();
    }
}
