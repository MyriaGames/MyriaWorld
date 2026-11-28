using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Myria.Mono.UI;

/// <summary>
/// The chat box (P4, online only), bottom left: recent lines that fade after a while, and an input
/// line while typing (Enter opens and sends, Escape closes; the world screen routes the keys).
/// It only shows text: what a typed line means is <see cref="Services.ChatCommands"/>' job.
/// </summary>
public sealed class ChatOverlay
{
    public const int MaxInput   = 500;     // the realm's limit
    public const int MaxLines   = 100;
    public const int ShownLines = 8;
    /// <summary>Seconds a line stays visible while not typing (then fades over a second).</summary>
    public const float LineLife = 12f;

    private const int Width = 420, LineH = 17, Margin = 14;

    private readonly List<(string Text, Color Color, double At)> _lines = new();
    private string _input = "";
    private double _now;

    public bool IsTyping { get; private set; }
    public string Input => _input;

    public void Open(string prefill = "")
    {
        IsTyping = true;
        _input = prefill;
    }

    public void Close()
    {
        IsTyping = false;
        _input = "";
    }

    /// <summary>Closes the input and returns what was typed.</summary>
    public string Submit()
    {
        string line = _input;
        Close();
        return line;
    }

    public void OnTextInput(char c)
    {
        if (!IsTyping) return;
        if (c == '\b') { if (_input.Length > 0) _input = _input[..^1]; }
        else if (!char.IsControl(c) && _input.Length < MaxInput) _input += c;
    }

    /// <summary>Adds a line (wrapped to the box's width when drawn).</summary>
    public void Add(string text, Color color)
    {
        foreach (var part in Wrap(Assets.SafeString(text)))
            _lines.Add((part, color, _now));
        if (_lines.Count > MaxLines) _lines.RemoveRange(0, _lines.Count - MaxLines);
    }

    public IReadOnlyList<string> Lines => _lines.Select(l => l.Text).ToList();

    public void Update(float dt) => _now += dt;

    public void Draw(SpriteBatch sb, int sw, int sh)
    {
        var font = Assets.FontSmall;
        int bottom = sh - 120;   // above the skill bar
        int inputY = bottom - LineH - 4;
        int firstY = inputY - ShownLines * LineH - 4;

        var shown = _lines.Skip(Math.Max(0, _lines.Count - ShownLines)).ToList();
        if (IsTyping)
        {
            Gfx.Rect(sb, Margin - 6, firstY - 4, Width + 12, bottom - firstY + 6, new Color(0, 0, 0, 140));
            string caret = (int)(_now * 2) % 2 == 0 ? "_" : " ";
            string input = "> " + Assets.SafeString(_input) + caret;
            // Show the end of a long input.
            while (input.Length > 2 && font.MeasureString(input).X > Width) input = "> ..." + input[6..];
            Gfx.Text(sb, font, input, new Vector2(Margin, inputY), Theme.Foreground);
        }

        int y = inputY - shown.Count * LineH - 4;
        foreach (var (text, color, at) in shown)
        {
            float age = (float)(_now - at);
            float alpha = IsTyping ? 1f : Math.Clamp(LineLife + 1f - age, 0f, 1f);
            if (alpha > 0f)
            {
                Gfx.Text(sb, font, text, new Vector2(Margin + 1, y + 1), Color.Black * (0.6f * alpha));
                Gfx.Text(sb, font, text, new Vector2(Margin, y), color * alpha);
            }
            y += LineH;
        }
    }

    private static IEnumerable<string> Wrap(string text)
    {
        var font = Assets.FontSmall;
        if (font == null || font.MeasureString(text).X <= Width) { yield return text; yield break; }
        string line = "";
        foreach (var word in text.Split(' '))
        {
            string next = line.Length == 0 ? word : line + " " + word;
            if (font.MeasureString(next).X > Width && line.Length > 0) { yield return line; line = "  " + word; }
            else line = next;
        }
        if (line.Length > 0) yield return line;
    }
}
