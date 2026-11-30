using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Items;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Services;

namespace Myria.Mono.UI;

public enum InventoryActionKind { Equip, Unequip, Use, DropOutside }

/// <summary>What the inventory window asks for: equip the bag item at <see cref="ItemIndex"/> (into
/// <see cref="Slot"/> when it was dropped on one), take off <see cref="Slot"/>, use a consumable, or
/// a bag item dragged out of the window and let go at <see cref="At"/> (on the hotbar, say).</summary>
public readonly record struct InventoryAction(InventoryActionKind Kind, int ItemIndex = -1, string? Slot = null, Point At = default);

/// <summary>
/// The inventory window, modelled on Myria.Wpf's inventory page: an equipment panel laid out like a
/// figure (helmet on top, chest, pants, boots below it; gloves right of the chest, the rings left of
/// it, the amulet right of the helmet, primary weapon left and secondary right of the pants, tools
/// right of the boots), where the six rings and the three tools are one slot each that opens a
/// flyout with the single slots on hover (also while dragging over it); a faint label until filled.
/// Then the backpack as a 7×7 grid of 64-pixel slots
/// (WPF's icons, rarity-coloured borders, stack counts) and the money bag. As in WPF: drag an item
/// onto an equipment slot to equip it, drag equipped gear back into the backpack (or right-click its
/// slot) to take it off, right-click a backpack item for Equip / Use, hover for its tooltip; a
/// banner says why something can't be equipped. Equipment and money bag sit left of the backpack
/// so the window fits a 720-pixel screen (WPF stacks them in a scrolling page).
/// </summary>
public sealed class InventoryOverlay
{
    private const int Pad = 14, HeaderH = 26, Cols = 7, Rows = 7, Cell = 64, PerPage = Cols * Rows;
    private const int SlotSize = 56, SlotStep = 62, SlotsPerRow = 4, Gap = 12;
    private const int LeftW = Pad * 2 + SlotsPerRow * SlotStep - 6, RightW = Pad * 2 + Cols * Cell;

    private int _page;
    private (bool FromBag, int Index, string? Slot, Point Start)? _press;
    private bool _dragging;
    private (Point At, List<(string Label, InventoryAction Action)> Entries)? _menu;
    private string? _notice;
    private float _noticeTimer;

    private readonly List<(Rectangle Rect, int Index)> _bagHits = new();
    private readonly List<(Rectangle Rect, string Slot)> _slotHits = new();
    private readonly List<(Rectangle Rect, InventoryAction Action)> _menuHits = new();
    private Rectangle _bagPanel, _eqPanel, _pagePrev, _pageNext;

    private enum Group { None, Rings, Tools }
    private Group _openGroup;
    private Rectangle _openGroupRect, _flyout;
    private readonly List<(Rectangle Rect, Group Group)> _groupHits = new();

    /// <summary>The figure: (slot or group, column, row) on a 3 × 4 grid.</summary>
    private static readonly (string? Slot, Group Group, int Col, int Row)[] Doll =
    {
        (EquipmentType.Helmet, Group.None, 1, 0), (EquipmentType.Accessory, Group.None, 2, 0),
        (null, Group.Rings, 0, 1), (EquipmentType.Armor, Group.None, 1, 1), (EquipmentType.Gloves, Group.None, 2, 1),
        (EquipmentType.Weapon, Group.None, 0, 2), (EquipmentType.Pants, Group.None, 1, 2), (EquipmentType.OffHand, Group.None, 2, 2),
        (EquipmentType.Boots, Group.None, 1, 3), (null, Group.Tools, 2, 3),
    };

    private static IReadOnlyList<string> SlotsOf(Group g) => g switch
    {
        Group.Rings => Enumerable.Range(1, EquipmentType.RingSlots).Select(EquipmentType.RingSlot).ToList(),
        Group.Tools => EquipmentType.ToolTypes.Select(EquipmentType.ToolSlot).ToList(),
        _           => [],
    };

    public void Reset() { _page = 0; _press = null; _dragging = false; _menu = null; _openGroup = Group.None; }

    /// <summary>The red banner (WPF's notification), shown for 4 seconds.</summary>
    public void Notify(string message) { _notice = message; _noticeTimer = 4f; }

    public void Update(float dt)
    {
        if (_noticeTimer > 0 && (_noticeTimer -= dt) <= 0) _notice = null;
    }

    // ── Input ─────────────────────────────────────────────────────────────────

    public InventoryAction? Handle(MouseState ms, MouseState prev, Character c)
    {
        var pos = ms.Position;
        bool leftDown = ms.LeftButton == ButtonState.Pressed && prev.LeftButton == ButtonState.Released;
        bool leftUp   = ms.LeftButton == ButtonState.Released && prev.LeftButton == ButtonState.Pressed;
        bool rightUp  = ms.RightButton == ButtonState.Released && prev.RightButton == ButtonState.Pressed;

        int wheel = ms.ScrollWheelValue - prev.ScrollWheelValue;
        if (wheel != 0 && _bagPanel.Contains(pos)) ChangePage(-Math.Sign(wheel), c);

        if (_menu is not null)
        {
            if (!leftUp && !rightUp) return null;
            var hit = _menuHits.FirstOrDefault(h => h.Rect.Contains(pos));
            _menu = null;
            return hit.Rect != Rectangle.Empty ? hit.Action : null;
        }

        if (leftDown)
        {
            if (_pagePrev.Contains(pos)) { ChangePage(-1, c); return null; }
            if (_pageNext.Contains(pos)) { ChangePage(+1, c); return null; }
            var bag = _bagHits.FirstOrDefault(h => h.Rect.Contains(pos));
            if (bag.Rect != Rectangle.Empty && bag.Index < c.Inventory.Items.Count) _press = (true, bag.Index, null, pos);
            var slot = _slotHits.FirstOrDefault(h => h.Rect.Contains(pos));
            if (slot.Rect != Rectangle.Empty && c.InSlot(slot.Slot) != null) _press = (false, -1, slot.Slot, pos);
        }

        if (_press is { } p && ms.LeftButton == ButtonState.Pressed
            && Math.Abs(pos.X - p.Start.X) + Math.Abs(pos.Y - p.Start.Y) > 5)
            _dragging = true;

        if (leftUp && _press is { } released)
        {
            bool wasDrag = _dragging;
            _press = null;
            _dragging = false;
            if (!wasDrag) return null;
            if (released.FromBag)
            {
                var target = _slotHits.FirstOrDefault(h => h.Rect.Contains(pos));
                if (target.Rect != Rectangle.Empty) return TryEquip(c, released.Index, target.Slot);
                // On the group's own slot: the first free ring (or the tool's slot).
                var group = _groupHits.FirstOrDefault(h => h.Rect.Contains(pos));
                if (group.Rect != Rectangle.Empty) return TryEquipGroup(c, released.Index, group.Group);
                if (!_bagPanel.Contains(pos) && !_eqPanel.Contains(pos))
                    return new InventoryAction(InventoryActionKind.DropOutside, released.Index, At: pos);
            }
            else if (_bagPanel.Contains(pos))
                return new InventoryAction(InventoryActionKind.Unequip, Slot: released.Slot);
            return null;
        }

        if (rightUp)
        {
            var bag = _bagHits.FirstOrDefault(h => h.Rect.Contains(pos));
            if (bag.Rect != Rectangle.Empty && bag.Index < c.Inventory.Items.Count)
            {
                var item = c.Inventory.Items[bag.Index];
                var entries = new List<(string, InventoryAction)>();
                if (item is EquipmentItem) entries.Add((L("mono.inventory.context.equip"), new InventoryAction(InventoryActionKind.Equip, bag.Index)));
                if (item is ConsumableItem) entries.Add((L("mono.inventory.context.use"), new InventoryAction(InventoryActionKind.Use, bag.Index)));
                if (entries.Count > 0) _menu = (pos, entries);
                return null;
            }
            var slot = _slotHits.FirstOrDefault(h => h.Rect.Contains(pos));
            if (slot.Rect != Rectangle.Empty && c.InSlot(slot.Slot) != null)
                _menu = (pos, [(L("mono.inventory.slot.unequip"), new InventoryAction(InventoryActionKind.Unequip, Slot: slot.Slot))]);
        }
        return null;
    }

    /// <summary>The bag item dropped on a slot, checked first as WPF does (class, level, slot).</summary>
    private InventoryAction? TryEquip(Character c, int index, string slot)
    {
        if (c.Inventory.Items[index] is not EquipmentItem eq) { Notify(L("mono.inventory.wrong_slot")); return null; }
        if (!eq.FitsClass(c)) { Notify(L("mono.inventory.wrong_class")); return null; }
        if (!eq.MeetsLevel(c)) { Notify(LF("mono.inventory.level_too_low", eq.RequiredLevel)); return null; }
        if (!EquipmentType.SlotsFor(eq.SlotType, eq.ToolType).Contains(slot, StringComparer.OrdinalIgnoreCase))
        { Notify(L("mono.inventory.wrong_slot")); return null; }
        return new InventoryAction(InventoryActionKind.Equip, index, slot);
    }

    private InventoryAction? TryEquipGroup(Character c, int index, Group group)
    {
        if (c.Inventory.Items[index] is not EquipmentItem eq
            || eq.SlotType != (group == Group.Rings ? EquipmentType.Ring : EquipmentType.Tool))
        { Notify(L("mono.inventory.wrong_slot")); return null; }
        if (!eq.FitsClass(c)) { Notify(L("mono.inventory.wrong_class")); return null; }
        if (!eq.MeetsLevel(c)) { Notify(LF("mono.inventory.level_too_low", eq.RequiredLevel)); return null; }
        return new InventoryAction(InventoryActionKind.Equip, index);
    }

    private void ChangePage(int by, Character c)
    {
        int pages = Math.Max(1, (c.Inventory.Items.Count + PerPage - 1) / PerPage);
        _page = Math.Clamp(_page + by, 0, pages - 1);
    }

    // ── Drawing ───────────────────────────────────────────────────────────────

    public void Draw(SpriteBatch sb, int sw, int sh, Character c, Point mouse)
    {
        _bagHits.Clear(); _slotHits.Clear(); _menuHits.Clear(); _groupHits.Clear();
        _pagePrev = _pageNext = Rectangle.Empty;
        int bagH = Pad * 2 + HeaderH + Rows * Cell + 24;
        int width = LeftW + Gap + RightW;
        int x0 = (sw - width) / 2, y0 = Math.Max(48, (sh - bagH) / 2);

        if (_notice is { } notice) DrawNotice(sb, new Rectangle(x0, y0 - 40, width, 32), notice);

        // Equipment: the figure, 3 columns × 4 rows, centred in the panel
        const int dollCols = 3, dollRows = 4;
        var eqPanel = new Rectangle(x0, y0, LeftW, Pad * 2 + HeaderH + dollRows * SlotStep);
        Panel(sb, eqPanel, L("mono.inventory.equipment.title"));
        _eqPanel = eqPanel;
        int dx = eqPanel.X + (LeftW - (dollCols * SlotStep - 6)) / 2, dy = eqPanel.Y + Pad + HeaderH;
        Group hoveredGroup = Group.None;
        foreach (var (slot, group, col, row) in Doll)
        {
            var r = new Rectangle(dx + col * SlotStep, dy + row * SlotStep, SlotSize, SlotSize);
            if (slot is not null) { DrawSlot(sb, r, slot, c, mouse); continue; }
            DrawGroupSlot(sb, r, group, c, mouse);
            _groupHits.Add((r, group));
            if (r.Contains(mouse)) { hoveredGroup = group; _openGroupRect = r; }
            else if (_openGroup == group) _openGroupRect = r;
        }
        // A group opens while hovered and stays open while the mouse is on its flyout (with a margin
        // bridging the gap); a context menu keeps it as it was.
        if (_menu is null)
        {
            if (hoveredGroup != Group.None) _openGroup = hoveredGroup;
            else if (_openGroup != Group.None) { var keep = _flyout; keep.Inflate(10, 10); if (!keep.Contains(mouse)) _openGroup = Group.None; }
        }

        // Money bag
        var money = new Rectangle(x0, eqPanel.Bottom + Gap, LeftW, Pad * 2 + HeaderH + 22);
        Panel(sb, money, L("mono.inventory.moneybag.title"));
        // WPF's gold diamond (the fonts have no ◆), then the coins.
        Gfx.Diamond(sb, new Vector2(money.X + Pad + 6, money.Y + Pad + HeaderH + 11), 5, Theme.Gold, 2f);
        Gfx.Text(sb, Assets.FontNormal, Assets.SafeString(c.Money.Balance.ToString()), new Vector2(money.X + Pad + 20, money.Y + Pad + HeaderH), Theme.GoldSoft);

        // Backpack
        _bagPanel = new Rectangle(x0 + LeftW + Gap, y0, RightW, bagH);
        Panel(sb, _bagPanel, L("mono.inventory.title"));
        var items = c.Inventory.Items;
        int pages = Math.Max(1, (items.Count + PerPage - 1) / PerPage);
        _page = Math.Clamp(_page, 0, pages - 1);
        int gx = _bagPanel.X + Pad, gy = _bagPanel.Y + Pad + HeaderH;
        for (int cell = 0; cell < PerPage; cell++)
        {
            int index = _page * PerPage + cell;
            var r = new Rectangle(gx + cell % Cols * Cell + 2, gy + cell / Cols * Cell + 2, Cell - 4, Cell - 4);
            bool hover = r.Contains(mouse);
            Gfx.Rect(sb, r, hover && index < items.Count ? Theme.BlueActive : Theme.PanelDark);
            if (index < items.Count)
            {
                var item = items[index];
                Gfx.Border(sb, r, ItemTooltip.RarityColor(item.Rarity));
                if (!(_dragging && _press is { FromBag: true } p && p.Index == index))
                {
                    Icon(sb, item, r, 4);
                    StackBadge(sb, r, item.StackSize);
                }
            }
            else Gfx.Border(sb, r, Theme.Gold * 0.25f);
            _bagHits.Add((r, index));
        }
        string count = $"{items.Count}/{c.Inventory.Capacity}";
        Gfx.Text(sb, Assets.FontSmall, count, new Vector2(_bagPanel.X + Pad, _bagPanel.Bottom - Pad - 16), Theme.ForegroundDim);
        if (pages > 1)
        {
            _pagePrev = new Rectangle(_bagPanel.Right - Pad - 104, _bagPanel.Bottom - Pad - 20, 24, 20);
            _pageNext = new Rectangle(_bagPanel.Right - Pad - 24, _bagPanel.Bottom - Pad - 20, 24, 20);
            Button(sb, _pagePrev, "<", mouse);
            Button(sb, _pageNext, ">", mouse);
            Gfx.TextCentered(sb, Assets.FontSmall, $"{_page + 1}/{pages}", new Rectangle(_pagePrev.Right, _pagePrev.Y, 56, 20), Theme.Foreground);
        }

        if (_openGroup != Group.None) DrawFlyout(sb, c, mouse);

        // Dragged item, context menu, tooltip
        if (_dragging && _press is { } drag)
        {
            var item = drag.FromBag ? (drag.Index < items.Count ? items[drag.Index] : null) : c.InSlot(drag.Slot!);
            if (item != null) Icon(sb, item, new Rectangle(mouse.X - 24, mouse.Y - 24, 48, 48), 0, 0.85f);
        }
        else if (_menu is { } menu) DrawMenu(sb, menu.At, menu.Entries, mouse);
        else if (HoveredItem(c, mouse) is { } hovered)
            ItemTooltip.Draw(sb, ItemTooltip.Build(hovered, c), mouse, sw, sh);
    }

    private void DrawSlot(SpriteBatch sb, Rectangle r, string slot, Character c, Point mouse)
    {
        var item = c.InSlot(slot);
        bool hover = r.Contains(mouse);
        Gfx.Rect(sb, r, hover ? Theme.BlueActive : Theme.PanelDark);
        Gfx.Border(sb, r, hover ? Theme.GoldSoft : Theme.Gold);
        if (item is null || (_dragging && _press is { FromBag: false } p && p.Slot == slot))
            Gfx.TextCentered(sb, Assets.FontSmall, Assets.SafeString(SlotHint(slot)), r, Theme.Foreground * 0.45f);
        else Icon(sb, item, r, 4);
        _slotHits.Add((r, slot));
    }

    /// <summary>A group's own slot: the first piece worn in it and how many of its slots are filled,
    /// or its label while empty.</summary>
    private void DrawGroupSlot(SpriteBatch sb, Rectangle r, Group group, Character c, Point mouse)
    {
        var slots = SlotsOf(group);
        var worn = slots.Select(c.InSlot).Where(i => i != null).ToList();
        bool active = r.Contains(mouse) || _openGroup == group;
        Gfx.Rect(sb, r, active ? Theme.BlueActive : Theme.PanelDark);
        Gfx.Border(sb, r, active ? Theme.GoldSoft : Theme.Gold);
        if (worn.Count == 0)
            Gfx.TextCentered(sb, Assets.FontSmall, Assets.SafeString(L(group == Group.Rings ? "mono.inventory.group.rings" : "mono.inventory.group.tools")),
                             r, Theme.Foreground * 0.45f);
        else Icon(sb, worn[0]!, r, 6, 0.9f);
        StackBadge(sb, r, $"{worn.Count}/{slots.Count}");
    }

    /// <summary>The open group's single slots, next to its slot: rings to the left (2 × 3), tools below.</summary>
    private void DrawFlyout(SpriteBatch sb, Character c, Point mouse)
    {
        var slots = SlotsOf(_openGroup);
        int cols = 3, rows = (slots.Count + cols - 1) / cols, fp = 8;
        int w = cols * SlotStep - 6 + 2 * fp, h = rows * SlotStep - 6 + 2 * fp;
        var g = _openGroupRect;
        _flyout = _openGroup == Group.Rings
            ? new Rectangle(g.X - 6 - w, g.Center.Y - h / 2, w, h)
            : new Rectangle(g.Right - w, g.Bottom + 6, w, h);
        Gfx.Rect(sb, _flyout, Theme.PanelBg);
        Gfx.Border(sb, _flyout, Theme.GoldSoft);
        for (int i = 0; i < slots.Count; i++)
            DrawSlot(sb, new Rectangle(_flyout.X + fp + i % cols * SlotStep, _flyout.Y + fp + i / cols * SlotStep, SlotSize, SlotSize),
                     slots[i], c, mouse);
    }

    private Item? HoveredItem(Character c, Point mouse)
    {
        var bag = _bagHits.FirstOrDefault(h => h.Rect.Contains(mouse));
        if (bag.Rect != Rectangle.Empty && bag.Index < c.Inventory.Items.Count) return c.Inventory.Items[bag.Index];
        var slot = _slotHits.FirstOrDefault(h => h.Rect.Contains(mouse));
        return slot.Rect != Rectangle.Empty ? c.InSlot(slot.Slot) : null;
    }

    private static string SlotHint(string slot)
    {
        string type = EquipmentType.ItemTypeOfSlot(slot);
        return type == EquipmentType.Tool
            ? L("mono.inventory.slot.tool." + slot[(slot.IndexOf(':') + 1)..].ToLowerInvariant())
            : L("mono.inventory.slot." + type.ToLowerInvariant());
    }

    private static void Icon(SpriteBatch sb, Item item, Rectangle r, int inset, float alpha = 1f)
    {
        if (ItemIcons.For(item) is not { } texture) return;
        sb.Draw(texture, new Rectangle(r.X + inset, r.Y + inset, r.Width - 2 * inset, r.Height - 2 * inset), Color.White * alpha);
    }

    private static void StackBadge(SpriteBatch sb, Rectangle r, int stack) => StackBadge(sb, r, stack.ToString());

    private static void StackBadge(SpriteBatch sb, Rectangle r, string text)
    {
        var size = Assets.FontSmall.MeasureString(text);
        var badge = new Rectangle(r.Right - (int)size.X - 9, r.Bottom - (int)size.Y - 5, (int)size.X + 6, (int)size.Y + 2);
        Gfx.Rect(sb, badge, new Color(3, 5, 6) * (0xAA / 255f));
        Gfx.Text(sb, Assets.FontSmall, text, new Vector2(badge.X + 3, badge.Y + 1), Theme.GoldSoft);
    }

    private static void Panel(SpriteBatch sb, Rectangle r, string title)
    {
        Gfx.Rect(sb, r, Theme.PanelBg);
        Gfx.Border(sb, r, Theme.Gold);
        var safe = Assets.SafeString(title);
        var size = Assets.FontSmall.MeasureString(safe);
        Gfx.Text(sb, Assets.FontSmall, safe, new Vector2(r.X + Pad, r.Y + Pad - 2), Theme.GoldSoft);
        int lx = r.X + Pad + (int)size.X + 10;
        Gfx.Rect(sb, lx, r.Y + Pad + (int)(size.Y / 2) - 2, r.Right - Pad - lx, 1, Theme.Gold * 0.3f);
    }

    private static void DrawNotice(SpriteBatch sb, Rectangle r, string text)
    {
        Gfx.Rect(sb, r, Theme.PanelDark);
        Gfx.Border(sb, r, Theme.Error);
        // A red "!" in place of WPF's warning sign (not in the fonts).
        var mark = new Rectangle(r.X + 8, r.Y + 7, 18, 18);
        Gfx.Rect(sb, mark, Theme.Error);
        Gfx.TextCentered(sb, Assets.FontSmall, "!", mark, Theme.Foreground);
        Gfx.Text(sb, Assets.FontSmall, Assets.SafeString(text), new Vector2(r.X + 34, r.Y + 8), Theme.Foreground);
    }

    private void DrawMenu(SpriteBatch sb, Point at, List<(string Label, InventoryAction Action)> entries, Point mouse)
    {
        int w = (int)entries.Max(e => Assets.FontSmall.MeasureString(Assets.SafeString(e.Label)).X) + 28;
        for (int i = 0; i < entries.Count; i++)
        {
            var r = new Rectangle(at.X, at.Y + i * 24, w, 24);
            Gfx.Rect(sb, r, r.Contains(mouse) ? Theme.BlueActive : Theme.PanelBg);
            Gfx.Border(sb, r, Theme.Gold * 0.7f);
            Gfx.Text(sb, Assets.FontSmall, Assets.SafeString(entries[i].Label), new Vector2(r.X + 12, r.Y + 4), Theme.Foreground);
            _menuHits.Add((r, entries[i].Action));
        }
    }

    private static void Button(SpriteBatch sb, Rectangle r, string label, Point mouse)
    {
        Gfx.Rect(sb, r, r.Contains(mouse) ? Theme.NavHover : Theme.PanelDark);
        Gfx.Border(sb, r, Theme.Gold * 0.6f);
        Gfx.TextCentered(sb, Assets.FontSmall, label, r, Theme.Foreground);
    }

    private static string L(string key) => WorldDataService.Localize(key);
    private static string LF(string key, params object[] args) => WorldDataService.LocalizeFormat(key, args);
}
