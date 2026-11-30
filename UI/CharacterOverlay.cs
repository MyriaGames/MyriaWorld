using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Services;
using Myria.Lib.Core.Services.Manager;
using Myria.Lib.Core.Systems;
using Myria.Mono.Services;

namespace Myria.Mono.UI;

public enum CharacterActionKind { None, Allocate, Close }

/// <summary>What a click in the character window asks for: <see cref="Stat"/> ("STR".."SPR") and
/// <see cref="Delta"/> (+1 spends a point, -1 takes one back).</summary>
public readonly record struct CharacterAction(CharacterActionKind Kind, string? Stat = null, int Delta = 0);

/// <summary>
/// The character window (Wpf's Character page): name, level and class, the XP, class XP, HP and MP
/// bars, the five attributes with + and − for unspent level-up points, and the combat values they
/// give. Owns no rules: + and − go through the game actions (the realm decides online).
/// </summary>
public sealed class CharacterOverlay
{
    public const int Width = 640, Height = 470;
    private const int Pad = 18;

    private static readonly (string Key, string Label)[] Attributes =
        [("STR", "str"), ("DEX", "dex"), ("END", "end"), ("INT", "int"), ("SPR", "spr")];

    private readonly List<(Rectangle Rect, CharacterAction Action)> _hits = new();

    public static Rectangle Bounds(int sw, int sh) => new((sw - Width) / 2, (sh - Height) / 2, Width, Height);

    public CharacterAction Click(Point at)
    {
        foreach (var (rect, action) in _hits)
            if (rect.Contains(at)) return action;
        return default;
    }

    public void Draw(SpriteBatch sb, int sw, int sh, Character c, string toggleKey, Point mouse)
    {
        _hits.Clear();
        var r = Bounds(sw, sh);
        var small = Assets.FontSmall;
        Gfx.Rect(sb, 0, 0, sw, sh, new Color(0, 0, 0, 140));
        Gfx.Rect(sb, r, Theme.PanelBg);
        Gfx.Border(sb, r, Theme.Gold * 0.85f, 2);

        // ── Header ────────────────────────────────────────────────────────────
        int x = r.X + Pad, y = r.Y + 12;
        Gfx.Text(sb, Assets.FontMedium, Assets.SafeString(c.Name), new Vector2(x, y), Theme.GoldSoft);
        string cls = L($"class.{c.Class}");
        string sub = LF("mono.character.subtitle", c.Level, cls, ClassManager.GetClassLevel(c, c.Class));
        var subSz = small.MeasureString(sub);
        Gfx.Text(sb, small, Assets.SafeString(sub), new Vector2(r.Right - Pad - subSz.X, y + 8), Theme.ForegroundDim);
        y += 40;

        // ── Bars ──────────────────────────────────────────────────────────────
        int barW = (Width - 2 * Pad - 12) / 2;
        string xpText = c.IsAtLevelCap ? L("mono.character.max")
            : $"{c.Experience} / {c.ExpForNextLvl}";
        float xpFrac = c.IsAtLevelCap || c.ExpForNextLvl <= 0 ? 1f : (float)c.Experience / c.ExpForNextLvl;
        long classXp = ClassManager.GetClassXp(c, c.Class);
        Bar(sb, x, y, barW, L("mono.character.xp"), xpText, xpFrac, new Color(150, 110, 220));
        Bar(sb, x + barW + 12, y, barW, L("mono.character.class_xp"), ClassXpService.FormatProgress(classXp),
            (float)ClassXpService.GetProgressFraction(classXp), new Color(205, 168, 100));
        y += 34;
        Bar(sb, x, y, barW, L("mono.inventory.stat.hp"), $"{c.CurrentHealth} / {c.MaxHealth}",
            c.MaxHealth > 0 ? (float)c.CurrentHealth / c.MaxHealth : 0f, new Color(190, 60, 60));
        Bar(sb, x + barW + 12, y, barW, L("mono.inventory.stat.mp"), $"{c.CurrentMana} / {c.MaxMana}",
            c.MaxMana > 0 ? (float)c.CurrentMana / c.MaxMana : 0f, new Color(60, 110, 200));
        y += 42;
        Gfx.Rect(sb, x, y, Width - 2 * Pad, 1, Theme.Gold * 0.3f);
        y += 12;

        // ── Attributes (left) ─────────────────────────────────────────────────
        int colW = (Width - 2 * Pad - 24) / 2;
        int ay = y;
        Gfx.Text(sb, Assets.FontNormal, L("mono.character.attributes"), new Vector2(x, ay), Theme.GoldSoft);
        int points = c.Stats.UnusedPoints;
        if (points > 0)
        {
            string pts = LF("mono.character.points", points);
            var pSz = small.MeasureString(pts);
            var pill = new Rectangle(x + colW - (int)pSz.X - 14, ay, (int)pSz.X + 14, 22);
            Gfx.Rect(sb, pill, Theme.Gold * 0.3f);
            Gfx.Border(sb, pill, Theme.Gold * 0.8f);
            Gfx.TextCentered(sb, small, pts, pill, Theme.GoldSoft);
        }
        ay += 32;
        foreach (var (key, label) in Attributes)
        {
            int total = key switch
            {
                "STR" => c.TotalSTR, "DEX" => c.TotalDEX, "END" => c.TotalEND, "INT" => c.TotalINT, _ => c.TotalSPR,
            };
            int added = c.Stats.GetBonus(key);
            Gfx.Text(sb, small, L($"mono.inventory.stat.{label}"), new Vector2(x, ay + 4), Theme.Foreground);
            Gfx.Text(sb, Assets.FontNormal, total.ToString(), new Vector2(x + 60, ay), Theme.GoldSoft);
            if (added > 0)
                Gfx.Text(sb, small, LF("mono.character.added", added), new Vector2(x + 110, ay + 4), Theme.ForegroundDim);
            var minus = new Rectangle(x + colW - 58, ay, 26, 24);
            var plus  = new Rectangle(x + colW - 28, ay, 26, 24);
            Button(sb, minus, "-", minus.Contains(mouse), added > 0);
            Button(sb, plus,  "+", plus.Contains(mouse), points > 0);
            if (added > 0)  _hits.Add((minus, new CharacterAction(CharacterActionKind.Allocate, key, -1)));
            if (points > 0) _hits.Add((plus,  new CharacterAction(CharacterActionKind.Allocate, key, +1)));
            ay += 32;
        }
        Gfx.Text(sb, small, L(points > 0 ? "mono.character.points_hint" : "mono.character.no_points"),
            new Vector2(x, ay + 6), Theme.ForegroundDim);

        // ── Combat values (right) ─────────────────────────────────────────────
        int cx = x + colW + 24, cy = y;
        Gfx.Text(sb, Assets.FontNormal, L("mono.character.combat"), new Vector2(cx, cy), Theme.GoldSoft);
        cy += 32;
        (string Label, string Value)[] combat =
        [
            (L("mono.inventory.stat.atk"),     c.TotalPhysicalAttack.ToString()),
            (L("mono.inventory.stat.matk"),    c.TotalMagicAttack.ToString()),
            (L("mono.inventory.stat.def"),     c.TotalPhysicalDefense.ToString()),
            (L("mono.inventory.stat.mdef"),    c.TotalMagicDefense.ToString()),
            (L("mono.inventory.stat.aim"),     c.TotalAim.ToString()),
            (L("mono.inventory.stat.evasion"), c.TotalEvasion.ToString()),
            (L("mono.inventory.stat.crit"),    $"{CombatSystem.CritChance(c) * 100f:0.#}%"),
            (L("mono.inventory.stat.block"),   $"{c.BlockChance * 100f:0.#}%"),
        ];
        foreach (var (label, value) in combat)
        {
            Gfx.Rect(sb, cx, cy, colW, 24, Theme.PanelDark);
            Gfx.Text(sb, small, label, new Vector2(cx + 8, cy + 4), Theme.Foreground);
            var vSz = small.MeasureString(value);
            Gfx.Text(sb, small, value, new Vector2(cx + colW - 8 - vSz.X, cy + 4), Theme.GoldSoft);
            cy += 26;
        }

        // ── Footer ────────────────────────────────────────────────────────────
        Gfx.Text(sb, small, LF("mono.character.footer_hint", toggleKey), new Vector2(x, r.Bottom - 32), Theme.ForegroundDim);
        var close = new Rectangle(r.Right - Pad - 110, r.Bottom - 40, 110, 28);
        Button(sb, close, L("mono.guild.close"), close.Contains(mouse), true);
        _hits.Add((close, new CharacterAction(CharacterActionKind.Close)));
    }

    private static void Bar(SpriteBatch sb, int x, int y, int w, string label, string text, float frac, Color fill)
    {
        var small = Assets.FontSmall;
        Gfx.Text(sb, small, label, new Vector2(x, y), Theme.ForegroundDim);
        var bar = new Rectangle(x + 70, y + 2, w - 70, 16);
        Gfx.Rect(sb, bar, Theme.PanelDark);
        Gfx.Rect(sb, bar.X, bar.Y, (int)(bar.Width * Math.Clamp(frac, 0f, 1f)), bar.Height, fill * 0.85f);
        Gfx.Border(sb, bar, Theme.Gold * 0.4f);
        Gfx.TextCentered(sb, small, Assets.SafeString(text), bar, Theme.Foreground);
    }

    private static void Button(SpriteBatch sb, Rectangle r, string label, bool hover, bool enabled)
    {
        float a = enabled ? 1f : 0.35f;
        Gfx.Rect(sb, r, (hover && enabled ? Theme.NavHover : Theme.PanelDark) * a);
        Gfx.Border(sb, r, Theme.Gold * (hover && enabled ? 0.9f : 0.5f) * a);
        Gfx.TextCentered(sb, Assets.FontSmall, label, r, Theme.Foreground * a);
    }

    private static string L(string key) => WorldDataService.Localize(key);
    private static string LF(string key, params object[] args) => WorldDataService.LocalizeFormat(key, args);
}
