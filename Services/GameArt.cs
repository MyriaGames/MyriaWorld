using Microsoft.Xna.Framework.Graphics;
using Myria.Lib.Core.Entities.Items;
using Myria.Lib.Core.Systems.Enums;

namespace Myria.Mono.Services;

/// <summary>
/// The painted art shared with Myria.Wpf (Data/art; sources and licences in CREDITS.md): skill icons
/// by skill id, gear/potion icons picked by what an item is (the same rules as Wpf's GameArt), and
/// monster portraits by monster id. Everything without art returns null, so callers keep their
/// vector icon or plain slot.
/// </summary>
public static class GameArt
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Data", "art");
    private static readonly Dictionary<string, Texture2D?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static Texture2D? SkillIcon(string? skillId) =>
        string.IsNullOrWhiteSpace(skillId) ? null : Load(Path.Combine("skills", skillId + ".png"));

    /// <summary>Any picture under Data/art by its path there (e.g. "items/bag.png"), or null.</summary>
    public static Texture2D? Art(string relative) => Load(relative.Replace('/', Path.DirectorySeparatorChar));

    public static Texture2D? MonsterPortrait(int monsterId) => Load(Path.Combine("portraits", monsterId + ".jpg"));

    public static Texture2D? ItemIcon(Item? item) =>
        PaintedItemIconName(item) is { } name ? Load(Path.Combine("items", name + ".png")) : null;

    /// <summary>The painted icon an item uses (file name without extension), or null. Pure, for tests.</summary>
    public static string? PaintedItemIconName(Item? item) => item switch
    {
        EquipmentItem e => GearIcon(e),
        ConsumableItem c when (c.ManaRestore > 0 || c.ManaPercent > 0) && c.HealAmount <= 0 && c.HealPercent <= 0 => "potionblue",
        ConsumableItem c when c.HealAmount > 0 || c.HealPercent > 0 => "potionred",
        InventoryExpansion => "bag",
        _ => null,
    };

    private static string? GearIcon(EquipmentItem e)
    {
        var cls = e.AllowedClasses;
        bool Has(string c) => cls.Contains(c, StringComparer.OrdinalIgnoreCase);
        bool plate = Has("Barbarian") || (Has("Knight") && !Has("Cleric"));
        bool leather = !plate && (Has("Rogue") || Has("Archer") || Has("Hunter")) && !Has("Cleric");
        return e.SlotType switch
        {
            EquipmentType.Weapon when Has("Archer") || Has("Hunter") => "crossbow",
            EquipmentType.Weapon when Has("Barbarian") && e.TwoHanded => "axe",
            EquipmentType.Weapon when cls.Count == 1 && Has("Rogue") => "swordblood",
            EquipmentType.Weapon when Has("Knight") || Has("Fighter") || Has("SoulsKnight") => "sword",
            EquipmentType.OffHand when Has("Knight") || Has("SoulsKnight") => Has("SoulsKnight") && !Has("Knight") ? "shield2" : "shield",
            EquipmentType.OffHand when Has("Fighter") => "axe",
            EquipmentType.OffHand when Has("Rogue") => "sword",
            EquipmentType.OffHand when Has("Cleric") => "bookholy",
            EquipmentType.Helmet => "helmet",
            EquipmentType.Armor when plate => "armor",
            EquipmentType.Armor when leather => "armorgold",
            EquipmentType.Gloves => "glove",
            EquipmentType.Pants => "legarmor",
            EquipmentType.Boots => "boots",
            EquipmentType.Ring => "ringmagic",
            _ => null,   // staves, scepters, orbs, robes, amulets, tools: the vector icon
        };
    }

    private static Texture2D? Load(string relative)
    {
        if (Cache.TryGetValue(relative, out var cached)) return cached;
        Texture2D? texture = null;
        string path = Path.Combine(Root, relative);
        if (File.Exists(path))
        {
            try { texture = Texture2D.FromFile(Myria.Mono.Screens.ScreenManager.Instance.GraphicsDevice, path); }
            catch (Exception ex) { CrashLogService.Write($"Loading art {relative}", ex); }
        }
        Cache[relative] = texture;
        return texture;
    }
}
