using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Mono.Services;

namespace Myria.Mono.UI;

public enum Shortcut { Menu, Inventory, Character, Skills, Jobs, Quests, Social }

/// <summary>
/// The bottom-right row of window icons (menu, inventory, character, skills, jobs, quests, social):
/// a click opens the window, hovering names it with its key in brackets. Also lays out the hotbar
/// beside it, centred on the screen unless that would run into the row.
/// </summary>
public static class ShortcutBar
{
    public const int Button = 40, Gap = 4, Margin = 12;
    public const int HotbarSlot = 54, HotbarGap = 4;

    public static readonly Shortcut[] All = Enum.GetValues<Shortcut>();

    public static Rectangle ButtonRect(int i, int sw, int sh)
    {
        int left = sw - Margin - All.Length * (Button + Gap) + Gap;
        return new Rectangle(left + i * (Button + Gap), sh - Margin - Button, Button, Button);
    }

    public static Rectangle Bounds(int sw, int sh)
    {
        var first = ButtonRect(0, sw, sh);
        return new Rectangle(first.X - 4, first.Y - 4, sw - Margin - first.X + 8, Button + 8);
    }

    public static Shortcut? At(Point p, int sw, int sh)
    {
        for (int i = 0; i < All.Length; i++)
            if (ButtonRect(i, sw, sh).Contains(p)) return All[i];
        return null;
    }

    // ── Hotbar layout ─────────────────────────────────────────────────────────

    private const int HotbarWidth = Hotbar.Size * (HotbarSlot + HotbarGap) - HotbarGap;

    public static Rectangle HotbarSlotRect(int i, int sw, int sh)
    {
        int x = Math.Min((sw - HotbarWidth) / 2, Bounds(sw, sh).X - 16 - HotbarWidth);
        x = Math.Max(Margin, x);
        return new Rectangle(x + i * (HotbarSlot + HotbarGap), sh - Margin - HotbarSlot, HotbarSlot, HotbarSlot);
    }

    public static Rectangle HotbarBounds(int sw, int sh)
    {
        var first = HotbarSlotRect(0, sw, sh);
        return new Rectangle(first.X - 6, first.Y - 6, HotbarWidth + 12, HotbarSlot + 12);
    }

    /// <summary>The hotbar slot under <paramref name="p"/>, or -1.</summary>
    public static int HotbarSlotAt(Point p, int sw, int sh)
    {
        for (int i = 0; i < Hotbar.Size; i++)
            if (HotbarSlotRect(i, sw, sh).Contains(p)) return i;
        return -1;
    }

    // ── Drawing ───────────────────────────────────────────────────────────────

    /// <param name="key">The key each window opens with (shown in the hover text).</param>
    /// <param name="isOpen">Whether a window is open (its icon lights up).</param>
    /// <param name="enabled">False greys an icon out (social, offline).</param>
    public static void Draw(SpriteBatch sb, int sw, int sh, Point mouse,
                            Func<Shortcut, string> key, Func<Shortcut, bool> isOpen, Func<Shortcut, bool> enabled)
    {
        var back = Bounds(sw, sh);
        Gfx.Rect(sb, back, new Color(0, 0, 0, 120));
        Shortcut? hovered = null;
        for (int i = 0; i < All.Length; i++)
        {
            var s = All[i];
            var r = ButtonRect(i, sw, sh);
            bool hover = r.Contains(mouse), on = isOpen(s), active = enabled(s);
            if (hover) hovered = s;
            Gfx.Rect(sb, r, on ? Theme.BlueActive : hover ? Theme.NavHover : Theme.PanelDark);
            Gfx.Border(sb, r, Theme.Gold * (on || hover ? 0.9f : 0.45f));
            DrawIcon(sb, s, new Rectangle(r.X + 4, r.Y + 4, r.Width - 8, r.Height - 8), active ? 1f : 0.35f);
        }

        if (hovered is { } h)
        {
            string text = Assets.SafeString($"{Label(h)} ({KeyName(key(h))})");
            var size = Assets.FontSmall.MeasureString(text);
            var r = ButtonRect(Array.IndexOf(All, h), sw, sh);
            var box = new Rectangle((int)(r.Center.X - size.X / 2f) - 8, r.Y - (int)size.Y - 14, (int)size.X + 16, (int)size.Y + 6);
            box.X = Math.Clamp(box.X, 4, sw - box.Width - 4);
            Gfx.Rect(sb, box, Theme.PanelBg);
            Gfx.Border(sb, box, Theme.Gold * 0.7f);
            Gfx.Text(sb, Assets.FontSmall, text, new Vector2(box.X + 8, box.Y + 3), Theme.GoldSoft);
        }
    }

    public static string Label(Shortcut s) => WorldDataService.Localize(s switch
    {
        Shortcut.Menu      => "mono.shortcut.menu",
        Shortcut.Inventory => "mono.shortcut.inventory",
        Shortcut.Character => "mono.shortcut.character",
        Shortcut.Skills    => "mono.shortcut.skills",
        Shortcut.Jobs      => "mono.shortcut.jobs",
        Shortcut.Quests    => "mono.shortcut.quests",
        _                  => "mono.shortcut.social",
    });

    /// <summary>A stored key name as players know it: "D1" is 1, "OemMinus" is -.</summary>
    public static string KeyName(string? key) => key switch
    {
        null or "" => "-",
        { Length: 2 } when key[0] == 'D' && char.IsDigit(key[1]) => key[1..],
        "OemMinus"     => "-",
        "OemPlus"      => "=",
        "OemComma"     => ",",
        "OemPeriod"    => ".",
        "OemQuestion"  => "/",
        "OemSemicolon" => ";",
        "OemQuotes"    => "'",
        "OemTilde"     => "`",
        "OemOpenBrackets"  => "[",
        "OemCloseBrackets" => "]",
        "OemPipe" or "OemBackslash" => "\\",
        "Escape"       => "Esc",
        _ when key.StartsWith("NumPad", StringComparison.Ordinal) => "Num" + key[6..],
        _ => key,
    };

    private static void DrawIcon(SpriteBatch sb, Shortcut s, Rectangle r, float alpha)
    {
        var tex = s switch
        {
            Shortcut.Inventory => GameArt.Art("items/bag.png"),
            Shortcut.Character => GameArt.Art("items/helmet.png"),
            Shortcut.Skills    => GameArt.Art("skills/arcane_surge.png"),
            Shortcut.Jobs      => ItemIcons.ForId("pickaxe"),
            Shortcut.Quests    => GameArt.Art("items/book.png"),
            _                  => null,
        };
        if (tex != null) { sb.Draw(tex, r, Color.White * alpha); return; }

        var c = Theme.GoldSoft * alpha;
        if (s == Shortcut.Menu)
        {
            // Three bars.
            int w = r.Width - 8, x = r.X + 4;
            for (int i = 0; i < 3; i++) Gfx.Rect(sb, x, r.Y + 6 + i * 9, w, 4, c);
        }
        else
        {
            // Two figures, one behind the other (friends and guild).
            Figure(sb, r.X + 15, r.Y + 3, Theme.ForegroundDim * alpha);
            Figure(sb, r.X + 7, r.Y + 7, c);
        }
    }

    private static void Figure(SpriteBatch sb, int x, int y, Color c)
    {
        Gfx.Rect(sb, x + 4, y, 8, 8, c);          // head
        Gfx.Rect(sb, x, y + 10, 16, 12, c);        // shoulders
    }
}
