using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Myria.Mono.UI;

public class UiTextBox
{
    private readonly Rectangle _bounds;
    private readonly SpriteFont _font;
    private string _text = "";
    private bool _focused;
    private double _blinkTimer;
    private bool _cursorOn = true;
    private MouseState _prev;

    public string    Text
    {
        get => _text;
        set => _text = MaxLength > 0 && value.Length > MaxLength ? value[..MaxLength] : value;
    }
    public bool      IsPassword { get; set; }
    public Rectangle Bounds     => _bounds;
    /// <summary>Dimmed hint shown while the box is empty and unfocused.</summary>
    public string    Placeholder { get; set; } = "";
    /// <summary>0 = unlimited.</summary>
    public int       MaxLength   { get; set; }
    /// <summary>When false the box ignores clicks and typing and draws dimmed.</summary>
    public bool      Enabled     { get; set; } = true;
    public bool      Focused
    {
        get => _focused;
        set { _focused = value; _cursorOn = true; _blinkTimer = 0; }
    }

    public UiTextBox(Rectangle bounds, SpriteFont font)
    {
        _bounds = bounds;
        _font   = font;
    }

    public void Update(GameTime gt)
    {
        var m = Mouse.GetState();
        if (Enabled && m.LeftButton == ButtonState.Pressed && _prev.LeftButton == ButtonState.Released)
            _focused = _bounds.Contains(m.Position);
        _prev = m;

        if (_focused)
        {
            _blinkTimer += gt.ElapsedGameTime.TotalSeconds;
            if (_blinkTimer >= 0.53)
            {
                _blinkTimer = 0;
                _cursorOn = !_cursorOn;
            }
        }
    }

    public void OnTextInput(char c)
    {
        if (!_focused || !Enabled) return;
        if (c == '\b')
        {
            if (_text.Length > 0) _text = _text[..^1];
        }
        else if (!char.IsControl(c) && (MaxLength <= 0 || _text.Length < MaxLength))
        {
            _text += c;
        }
    }

    public void Draw(SpriteBatch sb)
    {
        float a = Enabled ? 1f : 0.5f;
        Gfx.Rect(sb, _bounds, (_focused ? Theme.NavHover : Theme.PanelDark) * a);
        Gfx.Border(sb, _bounds, Theme.Gold * a);

        float textY = _bounds.Y + (_bounds.Height - _font.MeasureString("A").Y) / 2f;
        var textPos = new Vector2(_bounds.X + 12, MathF.Floor(textY));

        if (_text.Length == 0 && !_focused && Placeholder.Length > 0)
        {
            Gfx.Text(sb, _font, Placeholder, textPos, Theme.ForegroundDim * a);
            return;
        }

        // SafeString first: MeasureString throws on glyphs the SpriteFont doesn't contain.
        string display = IsPassword ? new string('*', _text.Length) : Assets.SafeString(_text);

        // Keep the tail (where the caret is) visible when the text is wider than the box.
        float maxW = _bounds.Width - 24 - _font.MeasureString("|").X;
        while (display.Length > 0 && _font.MeasureString(display).X > maxW)
            display = display[1..];

        if (_focused && _cursorOn) display += "|";
        Gfx.Text(sb, _font, display, textPos, Theme.Foreground * a);
    }
}
