using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Items;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Services;

namespace Myria.Mono.UI;

/// <summary>
/// An item's tooltip, as Myria.Wpf's ItemTooltipViewModel builds it: name (+upgrade), rarity, type,
/// the classes that may use it and the level it needs (green when you meet them, red when not), then
/// its stats compared with what you wear in that slot, its set's tiers, or a consumable's effects.
/// </summary>
public static class ItemTooltip
{
    public sealed record Line(string Text, Color Color, bool Divider = false, bool Title = false);

    private static readonly Color Compatible   = new(0x6F, 0xCF, 0x97);
    private static readonly Color Incompatible = new(0xCF, 0x66, 0x79);
    private static readonly Color Muted        = new(0x9A, 0x8A, 0x68);

    /// <summary>The rarity colours of Myria.Wpf's inventory (borders and tooltip).</summary>
    public static Color RarityColor(string rarity) => rarity switch
    {
        ItemRarity.Common    => new Color(160, 160, 160),
        ItemRarity.Uncommon  => new Color(30, 255, 0),
        ItemRarity.Rare      => new Color(0, 112, 221),
        ItemRarity.Epic      => new Color(163, 53, 238),
        ItemRarity.Unique    => new Color(170, 100, 100),
        ItemRarity.Legendary => new Color(255, 128, 0),
        ItemRarity.Godly     => new Color(255, 0, 0),
        _                    => new Color(160, 160, 160),
    };

    private static readonly (string Key, Func<EquipmentItem, float> Value, bool Percent)[] Stats =
    {
        ("atk", i => i.BonusATK, false), ("def", i => i.BonusDEF, false), ("matk", i => i.BonusMATK, false),
        ("mdef", i => i.BonusMDEF, false), ("str", i => i.BonusSTR, false), ("dex", i => i.BonusDEX, false),
        ("end", i => i.BonusEND, false), ("int", i => i.BonusINT, false), ("spr", i => i.BonusSPR, false),
        ("hp", i => i.BonusHP, false), ("mp", i => i.BonusMP, false), ("aim", i => i.BonusAim, true),
        ("evasion", i => i.BonusEvasion, true), ("crit", i => i.BonusCrit, true), ("block", i => i.BonusBlock, true),
    };

    public static List<Line> Build(Item item, Character? character)
    {
        var lines = new List<Line>();
        string upgrade = item is EquipmentItem { UpgradeLevel: >= 1 } u ? $" +{u.UpgradeLevel}" : "";
        lines.Add(new(WorldDataService.GetItemName(item) + upgrade, Theme.Foreground, Title: true));
        lines.Add(new($"{L("mono.inventory.tooltip.rarity")}: {item.Rarity}", RarityColor(item.Rarity)));
        lines.Add(new($"{L("mono.inventory.tooltip.type")}: {item.GetType().Name}", Theme.GoldSoft));

        if (item is EquipmentItem eq)
        {
            if (eq.AllowedClasses.Count > 0)
                lines.Add(new(string.Join(", ", eq.AllowedClasses.Select(c => L($"class.{c}"))),
                              character is null ? Muted : eq.FitsClass(character) ? Compatible : Incompatible));
            if (eq.RequiredLevel > 0)
                lines.Add(new(LF("mono.inventory.tooltip.required_level", eq.RequiredLevel),
                              character is null ? Muted : eq.MeetsLevel(character) ? Compatible : Incompatible));
        }
        else if (item is ConsumableItem { RequiredLevel: > 1 } usable)
            lines.Add(new(LF("mono.inventory.tooltip.required_level", usable.RequiredLevel),
                          character is null ? Muted : usable.MeetsLevel(character) ? Compatible : Incompatible));
        lines.Add(new("", Theme.Gold, Divider: true));

        if (item is EquipmentItem equip) AddStats(lines, equip, character);
        else if (item is ConsumableItem consumable)
        {
            int before = lines.Count;
            if (consumable.HealPercent > 0) lines.Add(new($"{L("mono.inventory.stat.heal")}: {consumable.HealPercent:0.#}%", Theme.Foreground));
            else if (consumable.HealAmount > 0) lines.Add(new($"{L("mono.inventory.stat.heal")}: {consumable.HealAmount}", Theme.Foreground));
            if (consumable.ManaPercent > 0) lines.Add(new($"{L("mono.inventory.stat.mana")}: {consumable.ManaPercent:0.#}%", Theme.Foreground));
            else if (consumable.ManaRestore > 0) lines.Add(new($"{L("mono.inventory.stat.mana")}: {consumable.ManaRestore}", Theme.Foreground));
            if (lines.Count == before) lines.Add(new(L("mono.inventory.tooltip.no_effects"), Theme.Foreground));
        }
        if (item is EquipmentItem) AddSetLines(lines, item, character);
        if (lines[^1].Divider) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    private static void AddStats(List<Line> lines, EquipmentItem equip, Character? character)
    {
        var equipped = character?.Equipped.GetValueOrDefault(equip.SlotType);
        bool compare = equipped != null && !ReferenceEquals(equipped, equip);
        int before = lines.Count;
        foreach (var (key, value, percent) in Stats)
        {
            float mine = value(equip), worn = compare ? value(equipped!) : 0f;
            if (mine <= 0 && worn <= 0) continue;
            string label = L($"mono.inventory.stat.{key}"), suffix = percent ? "%" : "";
            if (mine > 0)
            {
                string line = $"{label}: +{Number(mine)}{suffix}";
                if (compare && worn > 0 && MathF.Abs(mine - worn) >= 0.01f)
                {
                    float delta = mine - worn;
                    lines.Add(new($"{line} ({(delta > 0 ? "+" : "")}{Number(delta)}{suffix})", delta > 0 ? Compatible : Incompatible));
                }
                else lines.Add(new(line, Theme.Foreground));
            }
            else lines.Add(new($"+{Number(worn)}{suffix} {label}", Incompatible));   // given up by switching
        }
        if (lines.Count == before) lines.Add(new(L("mono.inventory.tooltip.no_bonuses"), Theme.Foreground));
    }

    private static void AddSetLines(List<Line> lines, Item item, Character? character)
    {
        if (Myria.Lib.Core.Services.Regestries.ItemSetRegistry.SetOf(item.Id) is not { } set) return;
        int worn = character is null ? 0 : Myria.Lib.Core.Services.Regestries.ItemSetRegistry.EquippedPieces(character, set);
        lines.Add(new(LF("mono.inventory.set.header", L(set.Name), worn, Math.Min(3, set.Items.Count)), Muted));
        foreach (var tier in set.Tiers.OrderBy(t => t.Pieces))
            foreach (var b in tier.Bonuses.Where(b => character is null || character.Skills.Any(s => s.Id == b.SkillId)))
            {
                string skill = Myria.Lib.Core.Services.Builder.SkillFactory.GetSkill(b.SkillId)?.Name ?? b.SkillId;
                var parts = new List<string>();
                if (b.Power != 0) parts.Add(LF("mono.inventory.set.power", Math.Round(b.Power * 100)));
                if (b.ManaCost != 0) parts.Add(LF("mono.inventory.set.mana", Math.Round(-b.ManaCost * 100)));
                if (b.Cooldown != 0) parts.Add(LF("mono.inventory.set.cooldown", -b.Cooldown));
                lines.Add(new(LF("mono.inventory.set.tier", tier.Pieces, L(skill), string.Join(", ", parts)),
                              worn >= tier.Pieces ? Compatible : Muted));
            }
    }

    /// <summary>Draws the tooltip next to <paramref name="at"/>, kept on screen (max 260 wide, as WPF's).</summary>
    public static void Draw(SpriteBatch sb, List<Line> lines, Point at, int sw, int sh)
    {
        const int pad = 10, maxW = 260;
        var small = Assets.FontSmall;
        var wrapped = new List<(string Text, Color Color, bool Divider, SpriteFont Font)>();
        foreach (var l in lines)
        {
            if (l.Divider) { wrapped.Add(("", l.Color, true, small)); continue; }
            var font = l.Title ? Assets.FontNormal : small;
            foreach (var part in Wrap(Assets.SafeString(l.Text), font, maxW - 2 * pad)) wrapped.Add((part, l.Color, false, font));
        }
        int w = (int)Math.Min(maxW, wrapped.Where(x => !x.Divider).Select(x => x.Font.MeasureString(x.Text).X).DefaultIfEmpty(0).Max() + 2 * pad);
        int h = 2 * pad + wrapped.Sum(x => x.Divider ? 9 : (int)x.Font.LineSpacing + 1);
        int x = at.X + 18, y = at.Y + 12;
        if (x + w > sw - 4) x = at.X - w - 12;
        if (y + h > sh - 4) y = Math.Max(4, sh - h - 4);
        var r = new Rectangle(x, y, w, h);
        Gfx.Rect(sb, r, Theme.PanelBg);
        Gfx.Border(sb, r, Theme.Gold);
        int cy = y + pad;
        foreach (var (text, color, divider, font) in wrapped)
        {
            if (divider) { Gfx.Rect(sb, x + pad, cy + 3, w - 2 * pad, 1, Theme.Gold * 0.3f); cy += 9; continue; }
            Gfx.Text(sb, font, text, new Vector2(x + pad, cy), color);
            cy += (int)font.LineSpacing + 1;
        }
    }

    internal static IEnumerable<string> Wrap(string text, SpriteFont font, float width)
    {
        if (font.MeasureString(text).X <= width) { yield return text; yield break; }
        var line = "";
        foreach (var word in text.Split(' '))
        {
            string next = line.Length == 0 ? word : line + " " + word;
            if (font.MeasureString(next).X > width && line.Length > 0) { yield return line; line = word; }
            else line = next;
        }
        if (line.Length > 0) yield return line;
    }

    private static string Number(float v) => v == MathF.Truncate(v) ? v.ToString("0") : v.ToString("0.##");
    private static string L(string key) => WorldDataService.Localize(key);
    private static string LF(string key, params object[] args) => WorldDataService.LocalizeFormat(key, args);
}
