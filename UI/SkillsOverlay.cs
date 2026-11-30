using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Skills;
using Myria.Lib.Core.Services.Builder;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Lib.Combat;
using Myria.Mono.Services;

namespace Myria.Mono.UI;

public enum SkillsActionKind { None, Close, Add, Remove, Drop }

/// <summary>What the skills window asks for: put <see cref="SkillId"/> on the hotbar (the first free
/// slot), take it off, or drop it at <see cref="At"/> (the screen finds the hotbar slot there).</summary>
public readonly record struct SkillsAction(SkillsActionKind Kind, string? SkillId = null, Point At = default);

/// <summary>
/// The skills window: every skill of the character's class, the learned ones and those still to
/// come (with the level they unlock at), and for the selected one what it costs and does. A learned
/// skill is dragged onto the hotbar, or put on it (or taken off) with the button.
/// </summary>
public sealed class SkillsOverlay
{
    public const int Width = 800, Height = 500;
    private const int Pad = 18, RowH = 42, ListW = 360;

    private string? _selected;
    private (string SkillId, Point Start)? _press;
    private bool _dragging;
    private readonly List<(Rectangle Rect, Skill Skill, bool Learned)> _rows = new();
    private Rectangle _addRect, _closeRect;

    public static Rectangle Bounds(int sw, int sh) => new((sw - Width) / 2, Math.Max(10, (sh - Height) / 2 - 30), Width, Height);

    public void Reset() { _press = null; _dragging = false; }

    /// <summary>The class's skills, by unlock level.</summary>
    public static List<Skill> ClassSkills(Character c) =>
        SkillFactory.All.Where(s => s.Class.Equals(c.Class, StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.MinLevel).ThenBy(s => s.Name, StringComparer.Ordinal).ToList();

    public SkillsAction Handle(MouseState ms, MouseState prev, Character c, Hotbar bar)
    {
        var pos = ms.Position;
        bool down = ms.LeftButton == ButtonState.Pressed && prev.LeftButton == ButtonState.Released;
        bool up   = ms.LeftButton == ButtonState.Released && prev.LeftButton == ButtonState.Pressed;

        if (down)
        {
            var row = _rows.FirstOrDefault(r => r.Rect.Contains(pos));
            if (row.Skill != null)
            {
                _selected = row.Skill.Id;
                if (row.Learned) _press = (row.Skill.Id, pos);
            }
        }
        if (_press is { } p && ms.LeftButton == ButtonState.Pressed
            && Math.Abs(pos.X - p.Start.X) + Math.Abs(pos.Y - p.Start.Y) > 5)
            _dragging = true;

        if (!up) return default;
        var press = _press;
        bool wasDrag = _dragging;
        _press = null;
        _dragging = false;
        if (wasDrag && press is { } dragged) return new SkillsAction(SkillsActionKind.Drop, dragged.SkillId, pos);
        if (_closeRect.Contains(pos)) return new SkillsAction(SkillsActionKind.Close);
        if (_addRect.Contains(pos) && _selected is { } id && c.Skills.Any(s => s.Id == id))
            return new SkillsAction(bar.IndexOf(HotbarEntry.Skill(id)) >= 0 ? SkillsActionKind.Remove : SkillsActionKind.Add, id);
        return default;
    }

    /// <param name="slotKey">The key of a hotbar slot (shown where a skill sits on the bar).</param>
    public void Draw(SpriteBatch sb, int sw, int sh, Character c, Hotbar bar, string toggleKey,
                     Func<int, string> slotKey, Point mouse)
    {
        _rows.Clear();
        _addRect = Rectangle.Empty;
        var r = Bounds(sw, sh);
        var small = Assets.FontSmall;
        // Dim the world but not the hotbar, where skills are dropped.
        Gfx.Rect(sb, 0, 0, sw, ShortcutBar.HotbarBounds(sw, sh).Y, new Color(0, 0, 0, 140));
        Gfx.Rect(sb, r, Theme.PanelBg);
        Gfx.Border(sb, r, Theme.Gold * 0.85f, 2);

        int x = r.X + Pad, y = r.Y + 12;
        Gfx.Text(sb, Assets.FontMedium, L("mono.skills.title"), new Vector2(x, y), Theme.GoldSoft);
        var all = ClassSkills(c);
        string sub = LF("mono.skills.subtitle", L($"class.{c.Class}"), c.Skills.Count, all.Count);
        var subSz = small.MeasureString(sub);
        Gfx.Text(sb, small, Assets.SafeString(sub), new Vector2(r.Right - Pad - subSz.X, y + 8), Theme.ForegroundDim);
        y += 44;

        // ── The list ──────────────────────────────────────────────────────────
        _selected ??= c.Skills.FirstOrDefault()?.Id ?? all.FirstOrDefault()?.Id;
        Skill? shown = null;
        foreach (var skill in all)
        {
            bool learned = c.Skills.Any(s => s.Id == skill.Id);
            var row = new Rectangle(x, y, ListW, RowH - 4);
            bool sel = skill.Id == _selected, hover = row.Contains(mouse);
            if (sel) shown = learned ? c.Skills.First(s => s.Id == skill.Id) : skill;
            Gfx.Rect(sb, row, sel ? Theme.BlueActive : hover ? Theme.NavHover : Theme.PanelDark);
            if (sel) Gfx.Rect(sb, row.X, row.Y, 3, row.Height, Theme.Gold);
            float a = learned ? 1f : 0.45f;
            var icon = GameArt.SkillIcon(skill.Id);
            var iconR = new Rectangle(x + 6, y + 2, RowH - 8, RowH - 8);
            if (icon != null && !(_dragging && _press?.SkillId == skill.Id)) sb.Draw(icon, iconR, Color.White * a);
            Gfx.Border(sb, iconR, Theme.Gold * 0.4f * a);
            Gfx.Text(sb, small, Assets.SafeString(skill.Name), new Vector2(iconR.Right + 8, y + 3), (learned ? Theme.Foreground : Theme.ForegroundDim));
            string note = learned ? LF("mono.world.skill_mana", skill.ManaCost) : LF("mono.skills.unlocks_at", skill.MinLevel);
            Gfx.Text(sb, small, Assets.SafeString(note), new Vector2(iconR.Right + 8, y + 19),
                learned ? new Color(120, 170, 255) : Theme.ForegroundDim);

            int slot = learned ? bar.IndexOf(HotbarEntry.Skill(skill.Id)) : -1;
            if (slot >= 0)
            {
                string k = ShortcutBar.KeyName(slotKey(slot));
                var kSz = small.MeasureString(k);
                var badge = new Rectangle(row.Right - (int)kSz.X - 16, y + 9, (int)kSz.X + 10, 20);
                Gfx.Rect(sb, badge, new Color(0, 0, 0, 150));
                Gfx.Border(sb, badge, Theme.Gold * 0.7f);
                Gfx.TextCentered(sb, small, k, badge, Theme.GoldSoft);
            }
            _rows.Add((row, skill, learned));
            y += RowH;
        }

        // ── The selected skill ────────────────────────────────────────────────
        int dx = x + ListW + 18, dy = r.Y + 56, dw = r.Right - Pad - dx;
        var pane = new Rectangle(dx - 8, dy - 6, dw + 8, r.Bottom - 56 - dy);
        Gfx.Rect(sb, pane, Theme.PanelDark);
        Gfx.Border(sb, pane, Theme.Gold * 0.3f);
        if (shown != null)
        {
            bool learned = c.Skills.Any(s => s.Id == shown.Id);
            var big = new Rectangle(dx, dy, 64, 64);
            if (GameArt.SkillIcon(shown.Id) is { } bigIcon) sb.Draw(bigIcon, big, Color.White * (learned ? 1f : 0.5f));
            Gfx.Border(sb, big, Theme.Gold * 0.6f);
            Gfx.Text(sb, Assets.FontNormal, Assets.SafeString(shown.Name), new Vector2(big.Right + 12, dy + 4), Theme.GoldSoft);
            Gfx.Text(sb, small, Assets.SafeString(TargetText(shown.Target) + "  ·  " + L(shown.Type == SkillType.Magical ? "mono.skills.magical" : "mono.skills.physical")),
                new Vector2(big.Right + 12, dy + 34), Theme.ForegroundDim);
            int ly = big.Bottom + 12;
            void Line(string text, Color col) { Gfx.Text(sb, small, Assets.SafeString(text), new Vector2(dx, ly), col); ly += small.LineSpacing + 2; }
            Line(LF("mono.world.skill_mana", shown.ManaCost), new Color(120, 170, 255));
            Line(LF("mono.skills.cooldown", CombatRules.SkillCooldown(shown).ToString("0.#")), Theme.Foreground);
            Line(LF("mono.skills.range", CombatRules.SkillRange(shown, c).ToString("0.#")), Theme.Foreground);
            ly += 6;
            foreach (var part in ItemTooltip.Wrap(Assets.SafeString(shown.Description ?? ""), small, dw - 8))
                Line(part, Theme.Foreground);
            ly += 6;
            Line(learned ? LF("mono.skills.learned_at", shown.MinLevel) : LF("mono.skills.unlocks_at", shown.MinLevel),
                learned ? new Color(120, 220, 80) : new Color(230, 160, 90));

            if (learned)
            {
                int slot = bar.IndexOf(HotbarEntry.Skill(shown.Id));
                if (slot >= 0) Line(LF("mono.skills.on_bar", ShortcutBar.KeyName(slotKey(slot))), Theme.GoldSoft);
                _addRect = new Rectangle(dx, pane.Bottom - 40, 180, 30);
                Button(sb, _addRect, L(slot >= 0 ? "mono.skills.remove" : "mono.skills.add"), _addRect.Contains(mouse));
            }
        }

        Gfx.Text(sb, small, LF("mono.skills.footer_hint", ShortcutBar.KeyName(toggleKey)), new Vector2(x, r.Bottom - 34), Theme.ForegroundDim);
        _closeRect = new Rectangle(r.Right - Pad - 110, r.Bottom - 42, 110, 28);
        Button(sb, _closeRect, L("mono.guild.close"), _closeRect.Contains(mouse));

        // The skill being dragged, under the mouse.
        if (_dragging && _press is { } drag && GameArt.SkillIcon(drag.SkillId) is { } dragIcon)
            sb.Draw(dragIcon, new Rectangle(mouse.X - 24, mouse.Y - 24, 48, 48), Color.White * 0.85f);
    }

    private static string TargetText(string? target) => L(target switch
    {
        SkillTarget.AllEnemies => "mono.skills.target_all_enemies",
        SkillTarget.Self       => "mono.skills.target_self",
        SkillTarget.SingleAlly => "mono.skills.target_ally",
        SkillTarget.AllAllies  => "mono.skills.target_all_allies",
        _                      => "mono.skills.target_enemy",
    });

    private static void Button(SpriteBatch sb, Rectangle r, string label, bool hover)
    {
        Gfx.Rect(sb, r, hover ? Theme.NavHover : Theme.PanelDark);
        Gfx.Border(sb, r, Theme.Gold * (hover ? 0.9f : 0.5f));
        Gfx.TextCentered(sb, Assets.FontSmall, Assets.SafeString(label), r, Theme.Foreground);
    }

    private static string L(string key) => WorldDataService.Localize(key);
    private static string LF(string key, params object[] args) => WorldDataService.LocalizeFormat(key, args);
}
