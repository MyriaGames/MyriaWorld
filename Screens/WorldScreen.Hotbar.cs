using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Myria.Lib.Core.Entities.Items;
using Myria.Lib.Core.Entities.Skills;
using Myria.Lib.Core.Services.Builder;
using Myria.Lib.Core.Systems.Enums;
using Myria.Mono.Lib.Actions;
using Myria.Mono.Lib.Monsters;
using Myria.Mono.Services;
using Myria.Mono.UI;
using Sfx = Myria.Mono.Services.AudioService.Sfx;

namespace Myria.Mono.Screens;

/// <summary>The hotbar (skills and items, bottom centre), the window icons (bottom right) and the
/// skills window. (Part of <see cref="WorldScreen"/>, split by area.)</summary>
public partial class WorldScreen
{
    private void SaveHotbar()
    {
        Myria.Mono.Services.SettingsService.Current.Hotbars[TrackKey] = _hotbar.Save();
        Myria.Mono.Services.SettingsService.Save();
    }

    /// <summary>A monster is after the player: items then wait <see cref="CharacterActions.ItemCooldownSeconds"/>
    /// between uses (the rules decide; this only shows it).</summary>
    private bool InCombatNow => _monsters.Any(m => m.State == MonsterAiState.Aggroed
                                                   && (_remote == null || TargetOf(m) is { } victim && IsMe(victim)));

    // ── Window icons ──────────────────────────────────────────────────────────

    private bool _shortcutPressed;

    /// <summary>A click on a window icon (pressed and let go on the row): opens that window, or
    /// closes it if it was open. True: the click was the row's.</summary>
    private bool HandleShortcutClick(MouseState ms)
    {
        if (_isDead || _dialogueOverlay.IsOpen || _remote?.Trade != null) { _shortcutPressed = false; return false; }
        bool down = ms.LeftButton == ButtonState.Pressed && _prevMouse.LeftButton == ButtonState.Released;
        bool up   = ms.LeftButton == ButtonState.Released && _prevMouse.LeftButton == ButtonState.Pressed;
        if (down) _shortcutPressed = ShortcutBar.At(ms.Position, _sw, _sh) != null;
        if (!up || !_shortcutPressed) return false;
        _shortcutPressed = false;
        if (ShortcutBar.At(ms.Position, _sw, _sh) is not { } s) return false;
        OpenShortcut(s);
        return true;
    }

    private bool IsShortcutOpen(Shortcut s) => s switch
    {
        Shortcut.Menu      => _showPause,
        Shortcut.Inventory => _showInventory,
        Shortcut.Character => _characterOpen,
        Shortcut.Skills    => _skillsOpen,
        Shortcut.Jobs      => _jobsOpen,
        Shortcut.Quests    => _questLogOverlay.IsOpen,
        _                  => (_friendsOpen && _remote?.Friends != null) || (_guildOpen && _remote?.Guild != null),
    };

    private string ShortcutKey(Shortcut s)
    {
        var k = Myria.Mono.Services.SettingsService.Current.Keybindings;
        return s switch
        {
            Shortcut.Menu      => "Escape",
            Shortcut.Inventory => k.ToggleInventory,
            Shortcut.Character => k.OpenCharacter,
            Shortcut.Skills    => k.OpenSkills,
            Shortcut.Jobs      => k.OpenJobs,
            Shortcut.Quests    => k.OpenQuestLog,
            _                  => k.OpenSocial,
        };
    }

    private void OpenShortcut(Shortcut s)
    {
        bool wasOpen = IsShortcutOpen(s);
        bool inventoryWasOpen = _showInventory;
        CloseWindows();
        if (wasOpen)
        {
            if (s == Shortcut.Inventory) AudioService.Play(Sfx.CloseMenu, 0.5f);
            return;
        }
        switch (s)
        {
            case Shortcut.Menu:      _showPause = true; break;
            case Shortcut.Inventory:
                _showInventory = true;
                _inventoryWindow.Reset();
                if (!inventoryWasOpen) AudioService.Play(Sfx.OpenMenu, 0.5f);
                break;
            case Shortcut.Character: _characterOpen = true; break;
            case Shortcut.Skills:    _skillsOpen = true; _skillsWindow.Reset(); break;
            case Shortcut.Jobs:      _jobsOpen = true; break;
            case Shortcut.Quests:    _questLogOverlay.Open(_player, _trackedQuest); break;
            case Shortcut.Social:    OpenSocial(); break;
        }
    }

    /// <summary>Every window the icons open, plus an NPC's, the map and fast travel.</summary>
    private void CloseWindows()
    {
        _showPause = _showInventory = _characterOpen = _skillsOpen = _jobsOpen = false;
        if (_questLogOverlay.IsOpen) _questLogOverlay.Close();
        _friendsOpen = _guildOpen = false;
        _npcDialog = null;
        _activeService = "";
        _worldMap.Close();
        _fastTravel.Close();
    }

    private void DrawShortcuts(SpriteBatch sb) =>
        ShortcutBar.Draw(sb, _sw, _sh, Mouse.GetState().Position, ShortcutKey, IsShortcutOpen,
            s => s != Shortcut.Social || _remote != null);

    // ── Skills window ─────────────────────────────────────────────────────────

    private void RunSkillsAction(SkillsAction a)
    {
        switch (a.Kind)
        {
            case SkillsActionKind.Close: _skillsOpen = false; return;
            case SkillsActionKind.Add when a.SkillId is { } add:
                if (!_hotbar.Add(HotbarEntry.Skill(add))) { AddFloatText(L("mono.hotbar.full"), Theme.Error); return; }
                break;
            case SkillsActionKind.Remove when a.SkillId is { } remove:
                _hotbar.Clear(_hotbar.IndexOf(HotbarEntry.Skill(remove)));
                break;
            case SkillsActionKind.Drop when a.SkillId is { } drop:
                int slot = ShortcutBar.HotbarSlotAt(a.At, _sw, _sh);
                if (slot < 0) return;
                _hotbar.Set(slot, HotbarEntry.Skill(drop));
                break;
            default: return;
        }
        SaveHotbar();
        AudioService.Play(Sfx.Equip, 0.3f, 0.3f);
    }

    // ── Using the hotbar ──────────────────────────────────────────────────────

    private void UseHotbarSlot(int slot)
    {
        switch (_hotbar[slot])
        {
            case { Kind: HotbarKind.Skill }:
                if (_hotbar.SkillIn(slot, _player) is { } skill) TryActivateSkill(skill);
                break;
            case { Kind: HotbarKind.Item } item:
                int index = Hotbar.UsableIndex(_player, item.Id);
                if (index >= 0) UseItemAt(index, msg => AddFloatText(msg, Theme.Error));
                else AddFloatText(L(Hotbar.CountOf(_player, item.Id) > 0 ? "mono.hotbar.not_usable" : "mono.hotbar.none_left"),
                                  Theme.ForegroundDim);
                break;
        }
    }

    /// <summary>Uses the inventory item at <paramref name="index"/> (from the inventory window or the
    /// hotbar) through the actions; <paramref name="refuse"/> words why not.</summary>
    private void UseItemAt(int index, Action<string> refuse)
    {
        var item = _player.Inventory.Items[index];
        bool fighting = InCombatNow;
        if (fighting && _itemCooldown > 0f) { refuse(L("mono.hotbar.item_cooldown")); return; }
        _runner.Run(_actions.UseItemAsync(new ItemRef(item.Id, index)), r =>
        {
            if (r.Success)
            {
                if (fighting) _itemCooldown = CharacterActions.ItemCooldownSeconds;
                AudioService.Play(Sfx.PickUp, 0.4f, 0.4f);
                return;
            }
            refuse(r.Reason switch
            {
                "level_too_low" when item is ConsumableItem c => LF("mono.inventory.level_too_low_use", c.RequiredLevel),
                "item_cooldown" => L("mono.hotbar.item_cooldown"),
                "not_usable"    => L("mono.hotbar.not_usable"),
                _               => GearRefusal(r.Reason, 0),
            });
        });
    }

    /// <summary>Press and let go on a slot uses it; dragging moves it to another slot (swapping) or,
    /// let go off the bar, takes it off; a right-click takes it off too.</summary>
    private void HandleHotbarMouse(MouseState ms)
    {
        var pos = ms.Position;
        bool down    = ms.LeftButton == ButtonState.Pressed && _prevMouse.LeftButton == ButtonState.Released;
        bool up      = ms.LeftButton == ButtonState.Released && _prevMouse.LeftButton == ButtonState.Pressed;
        bool rightUp = ms.RightButton == ButtonState.Released && _prevMouse.RightButton == ButtonState.Pressed;
        int at = ShortcutBar.HotbarSlotAt(pos, _sw, _sh);

        if (down && at >= 0) _hotbarPress = (at, pos);
        if (_hotbarPress is { } p && ms.LeftButton == ButtonState.Pressed && _hotbar[p.Slot] != null
            && Math.Abs(pos.X - p.Start.X) + Math.Abs(pos.Y - p.Start.Y) > 5)
            _hotbarDragging = true;

        if (up && _hotbarPress is { } released)
        {
            bool dragged = _hotbarDragging;
            _hotbarPress = null;
            _hotbarDragging = false;
            if (dragged)
            {
                if (at >= 0) _hotbar.Swap(released.Slot, at);
                else if (!ShortcutBar.HotbarBounds(_sw, _sh).Contains(pos)) _hotbar.Clear(released.Slot);
                SaveHotbar();
            }
            else if (at == released.Slot) UseHotbarSlot(at);
        }
        if (rightUp && at >= 0 && _hotbar[at] != null) { _hotbar.Clear(at); SaveHotbar(); }
    }

    // ── Drawing the hotbar ────────────────────────────────────────────────────

    private readonly Dictionary<string, Item?> _itemLooks = new();

    /// <summary>An item for a slot's icon and tooltip: a copy in the inventory, else the template
    /// (so a slot with none left still shows what it was).</summary>
    private Item? ItemLook(string id)
    {
        var owned = _player.Inventory.Items.FirstOrDefault(i => i.Id == id);
        if (owned != null) return owned;
        if (!_itemLooks.TryGetValue(id, out var look))
            _itemLooks[id] = look = ItemFactory.TryCreateItem(id, out var made) ? made : null;
        return look;
    }

    private Texture2D? IconOf(HotbarEntry e) =>
        e.Kind == HotbarKind.Skill ? GameArt.SkillIcon(e.Id) : ItemIcons.For(ItemLook(e.Id));

    private void DrawHotbar(SpriteBatch sb)
    {
        var keys = Myria.Mono.Services.SettingsService.Current.Keybindings.HotbarKeys();
        var mouse = Mouse.GetState().Position;
        var small = Assets.FontSmall;
        Gfx.Rect(sb, ShortcutBar.HotbarBounds(_sw, _sh), new Color(0, 0, 0, 110));
        int hovered = -1;

        for (int i = 0; i < Hotbar.Size; i++)
        {
            var slot = ShortcutBar.HotbarSlotRect(i, _sw, _sh);
            if (slot.Contains(mouse)) hovered = i;
            var entry = _hotbar[i];
            bool beingDragged = _hotbarDragging && _hotbarPress?.Slot == i;

            if (entry is null || beingDragged)
            {
                Gfx.Rect(sb, slot, new Color(18, 14, 22, 170));
                Gfx.Border(sb, slot, Theme.Gold * 0.2f);
            }
            else if (entry.Value.Kind == HotbarKind.Skill)
                DrawSkillSlot(sb, slot, _hotbar.SkillIn(i, _player));
            else
                DrawItemSlot(sb, slot, entry.Value.Id);

            // The slot's key, top left.
            string key = ShortcutBar.KeyName(keys[i]);
            var kSz = small.MeasureString(key);
            Gfx.Rect(sb, slot.X + 2, slot.Y + 2, (int)kSz.X + 6, (int)kSz.Y, new Color(0, 0, 0, 150));
            Gfx.Text(sb, small, key, new Vector2(slot.X + 5, slot.Y + 2), entry is null ? Theme.ForegroundDim : Theme.Foreground);
        }

        if (_hotbarDragging && _hotbarPress is { } drag && _hotbar[drag.Slot] is { } dragged && IconOf(dragged) is { } icon)
            sb.Draw(icon, new Rectangle(mouse.X - 24, mouse.Y - 24, 48, 48), Color.White * 0.85f);
        else if (hovered >= 0 && !AnyPanelOpen && _hotbar[hovered] is { } h)
            DrawHotbarTooltip(sb, hovered, h, mouse);
    }

    private void DrawSkillSlot(SpriteBatch sb, Rectangle slot, Skill? skill)
    {
        if (skill is null) { Gfx.Rect(sb, slot, new Color(18, 14, 22, 170)); Gfx.Border(sb, slot, Theme.Gold * 0.2f); return; }
        var small = Assets.FontSmall;
        bool hasMana   = _player.CurrentMana >= skill.ManaCost;
        bool hasTarget = skill.Target != SkillTarget.SingleEnemy || (_target is { IsAlive: true });
        bool onCd      = _cooldowns.ContainsKey(skill.Id);
        bool usable    = hasMana && hasTarget && !onCd;

        Gfx.Rect(sb, slot, usable ? Theme.PanelDark : new Color(18, 14, 22, 210));
        var icon = GameArt.SkillIcon(skill.Id);
        if (icon != null)
            sb.Draw(icon, new Rectangle(slot.X + 2, slot.Y + 2, slot.Width - 4, slot.Height - 4), onCd ? Color.Gray * 0.6f : Color.White);
        else
        {
            string name = skill.Name.Length > 8 ? skill.Name[..8] : skill.Name;
            var nSz = small.MeasureString(name);
            Gfx.Text(sb, small, name, new Vector2(slot.X + (slot.Width - nSz.X) / 2f, slot.Y + 20), usable ? Theme.Foreground : Theme.ForegroundDim);
        }
        // Why it can't be used, as a tint: red = no target, blue = not enough mana
        if (!hasTarget)    Gfx.Rect(sb, slot, new Color(120, 20, 10, 45));
        else if (!hasMana) Gfx.Rect(sb, slot, new Color(10, 20, 120, 110));
        Gfx.Border(sb, slot, !hasTarget ? new Color(200, 80, 50) : usable ? Theme.Gold * 0.75f : Theme.Gold * 0.25f);

        // Mana cost, bottom left
        string mp = $"{skill.ManaCost}";
        var mSz = small.MeasureString(mp);
        Gfx.Rect(sb, slot.X + 2, slot.Bottom - (int)mSz.Y - 2, (int)mSz.X + 6, (int)mSz.Y, new Color(0, 0, 0, 150));
        Gfx.Text(sb, small, mp, new Vector2(slot.X + 5, slot.Bottom - mSz.Y - 2), hasMana ? new Color(120, 170, 255) : new Color(230, 100, 90));

        if (onCd && _cooldowns.TryGetValue(skill.Id, out float cd))
            CooldownCover(sb, slot, cd, Myria.Mono.Lib.Combat.CombatRules.SkillCooldown(skill));
    }

    private void DrawItemSlot(SpriteBatch sb, Rectangle slot, string itemId)
    {
        var small = Assets.FontSmall;
        var look = ItemLook(itemId);
        int count = Hotbar.CountOf(_player, itemId);
        bool usable = look is ConsumableItem;
        Gfx.Rect(sb, slot, count > 0 ? Theme.PanelDark : new Color(18, 14, 22, 210));
        if (ItemIcons.For(look) is { } icon)
            sb.Draw(icon, new Rectangle(slot.X + 5, slot.Y + 5, slot.Width - 10, slot.Height - 10), count > 0 ? Color.White : Color.Gray * 0.45f);
        Gfx.Border(sb, slot, look != null ? ItemTooltip.RarityColor(look.Rarity) * (count > 0 ? 0.9f : 0.35f) : Theme.Gold * 0.25f);

        // How many the inventory holds, bottom right.
        string n = count.ToString();
        var nSz = small.MeasureString(n);
        Gfx.Rect(sb, slot.Right - (int)nSz.X - 8, slot.Bottom - (int)nSz.Y - 2, (int)nSz.X + 6, (int)nSz.Y, new Color(0, 0, 0, 160));
        Gfx.Text(sb, small, n, new Vector2(slot.Right - nSz.X - 5, slot.Bottom - nSz.Y - 2), count > 0 ? Theme.Foreground : new Color(230, 100, 90));

        if (usable && _itemCooldown > 0f) CooldownCover(sb, slot, _itemCooldown, CharacterActions.ItemCooldownSeconds);
    }

    private static void CooldownCover(SpriteBatch sb, Rectangle slot, float left, float total)
    {
        float frac = Math.Clamp(left / Math.Max(0.01f, total), 0f, 1f);
        Gfx.Rect(sb, slot.X, slot.Y, slot.Width, (int)(slot.Height * frac), new Color(0, 0, 0, 160));
        string t = $"{left:F1}";
        var tSz = Assets.FontSmall.MeasureString(t);
        Gfx.Text(sb, Assets.FontSmall, t, new Vector2(slot.X + (slot.Width - tSz.X) / 2f, slot.Y + slot.Height / 2f - 7f), Theme.Gold);
    }

    private void DrawHotbarTooltip(SpriteBatch sb, int slotIndex, HotbarEntry entry, Point mouse)
    {
        if (entry.Kind == HotbarKind.Item)
        {
            if (ItemLook(entry.Id) is { } look)
            {
                var lines = ItemTooltip.Build(look, _player);
                lines.Add(new ItemTooltip.Line(LF("mono.hotbar.in_bag", Hotbar.CountOf(_player, entry.Id)), Theme.GoldSoft));
                ItemTooltip.Draw(sb, lines, new Point(mouse.X, mouse.Y - 200), _sw, _sh);
            }
            return;
        }
        if (_hotbar.SkillIn(slotIndex, _player) is not { } skill) return;
        var slot = ShortcutBar.HotbarSlotRect(slotIndex, _sw, _sh);
        bool hasTarget = skill.Target != SkillTarget.SingleEnemy || (_target is { IsAlive: true });
        bool hasMana = _player.CurrentMana >= skill.ManaCost;
        var text = new List<(string Text, Color Color)> { (Assets.SafeString(skill.Name), Theme.GoldSoft),
                                                          (LF("mono.world.skill_mana", skill.ManaCost), new Color(120, 170, 255)) };
        if (!hasTarget) text.Add((L("mono.world.target_label"), new Color(220, 100, 70)));
        else if (!hasMana) text.Add((L("mono.world.skill_no_mana"), new Color(220, 100, 70)));
        float w = text.Max(l => Assets.FontSmall.MeasureString(l.Text).X) + 16;
        int lh = Assets.FontSmall.LineSpacing;
        var box = new Rectangle((int)(slot.Center.X - w / 2f), slot.Y - text.Count * lh - 14, (int)w, text.Count * lh + 8);
        box.X = Math.Clamp(box.X, 4, _sw - box.Width - 4);
        Gfx.Rect(sb, box, Theme.PanelBg);
        Gfx.Border(sb, box, Theme.Gold * 0.7f);
        for (int l = 0; l < text.Count; l++)
            Gfx.Text(sb, Assets.FontSmall, text[l].Text, new Vector2(box.X + 8, box.Y + 4 + l * lh), text[l].Color);
    }
}
