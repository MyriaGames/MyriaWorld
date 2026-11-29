using Microsoft.Xna.Framework.Graphics;
using Myria.Lib.Core.Entities.Items;

namespace Myria.Mono.Services;

/// <summary>
/// Item icons, as Myria.Wpf picks them: the painted icon (<see cref="GameArt.ItemIcon"/>) if the item
/// has one, else Wpf's vector icon rendered to a PNG (Data/icons/items, by Tools/IconRenderer), looked
/// up like WPF's IconTemplateSelector: "Icon.&lt;item id&gt;", else "Icon.Default". Loaded on first use
/// and kept; a missing folder just means no icons (the slot stays empty).
/// </summary>
public static class ItemIcons
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Data", "icons", "items");
    private static readonly Dictionary<string, Texture2D?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static Texture2D? For(Item? item) => item is null ? null : GameArt.ItemIcon(item) ?? ForId(item.Id);

    public static Texture2D? ForId(string id)
        => Load("Icon." + id) ?? Load("Icon.Default");

    private static Texture2D? Load(string key)
    {
        if (Cache.TryGetValue(key, out var cached)) return cached;
        Texture2D? texture = null;
        string path = Path.Combine(Folder, key + ".png");
        if (File.Exists(path))
        {
            try { texture = Texture2D.FromFile(Myria.Mono.Screens.ScreenManager.Instance.GraphicsDevice, path); }
            catch (Exception ex) { CrashLogService.Write($"Loading icon {key}", ex); }
        }
        Cache[key] = texture;
        return texture;
    }
}
