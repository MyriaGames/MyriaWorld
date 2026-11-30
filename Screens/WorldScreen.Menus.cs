using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Myria.Lib.Core.Entities.Effects;
using Myria.Lib.Core.Entities.Maps;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.NPCs;
using Myria.Lib.Core.Entities.Skills;
using Myria.Lib.Core.Entities.Items;
using Myria.Lib.Core.Services;
using Myria.Lib.Core.Services.Manager;
using Myria.Lib.Core.Systems;
using Myria.Lib.Core.Systems.Enums;
using Myria.Lib.Core.Systems.Events;
using Myria.Mono.Actions;
using Myria.Mono.Lib.Actions;
using Myria.Mono.Lib.Net;
using Myria.Mono.Services;
using Myria.Mono.UI;
using Myria.Mono.World;
using Sfx = Myria.Mono.Services.AudioService.Sfx;

namespace Myria.Mono.Screens;

/// <summary>The pause menu, the inventory window bridge, layout helpers and the player figure geometry. (Part of <see cref="WorldScreen"/>, split by area.)</summary>
public partial class WorldScreen
{
    // Pause menu ──────────────────────────────────────────────────────────────

    private Rectangle PausePanel()
    {
        const int w = 320, h = 308;
        return new Rectangle((_sw - w) / 2, (_sh - h) / 2, w, h);
    }

    private Rectangle PauseBtn(Rectangle panel, int index)
    {
        const int bw = 260, bh = 50, gap = 10;
        int x = panel.X + (panel.Width - bw) / 2;
        int y = panel.Y + 60 + index * (bh + gap);
        return new Rectangle(x, y, bw, bh);
    }

    private void HandlePauseClick(MouseState ms)
    {
        if (ms.LeftButton != ButtonState.Released || _prevMouse.LeftButton != ButtonState.Pressed) return;
        var pos = ms.Position;
        var pan = PausePanel();
        if (PauseBtn(pan, 0).Contains(pos)) { _showPause = false; }               // Resume
        if (PauseBtn(pan, 1).Contains(pos)) QuickSave();                           // Save
        if (PauseBtn(pan, 2).Contains(pos)) { _showPause = false;                 // Settings
            ScreenManager.Instance.Navigate(new SettingsScreen()); }
        if (PauseBtn(pan, 3).Contains(pos)) { _showPause = false;                 // Main Menu
            ScreenManager.Instance.GoBack(); }
    }

    private void DrawPauseOverlay(SpriteBatch sb)
    {
        Gfx.Rect(sb, 0, 0, _sw, _sh, new Color(0, 0, 0, 150));

        var pan = PausePanel();
        Gfx.Rect(sb, pan, Theme.PanelBg);
        Gfx.Border(sb, pan, Theme.Gold);

        // Title
        string ttl = WorldDataService.Localize("mono.pause.title");
        var tSz = Assets.FontMedium.MeasureString(ttl);
        Gfx.Text(sb, Assets.FontMedium, ttl,
            new Vector2(pan.X + (pan.Width - tSz.X) / 2f, pan.Y + 10), Theme.GoldSoft);

        // Buttons
        (string Label, bool Enabled)[] items =
        {
            (WorldDataService.Localize("mono.pause.resume"),   true),
            (WorldDataService.Localize("mono.pause.save"),     true),
            (WorldDataService.Localize("mono.pause.settings"), true),
            (WorldDataService.Localize("mono.pause.main_menu"),true),
        };

        var hovered = Mouse.GetState().Position;
        for (int i = 0; i < items.Length; i++)
        {
            var r = PauseBtn(pan, i);
            bool over = r.Contains(hovered);
            Gfx.Rect(sb, r, over ? Theme.NavHover : Theme.PanelDark);
            Gfx.Border(sb, r, Theme.Gold * (over ? 0.9f : 0.35f));
            if (over) Gfx.Rect(sb, r.X, r.Y, 4, r.Height, Theme.Gold);
            Gfx.TextCentered(sb, Assets.FontNormal, items[i].Label, r,
                over ? Theme.GoldSoft : Theme.Foreground);
        }
    }

    private void QuickSave()
    {
        _showPause = false;
        if (Online) { AddFloatText(L("mono.world.online_autosave"), Theme.ForegroundDim); return; }
        if (SaveGame()) _savedFlashTimer = SavedFlashTime;
    }

    /// <summary>
    /// Writes the character and its world progress (incl. exact position). Used by quicksave and
    /// every autosave trigger. Never throws: a failed save (disk full, file locked) is logged and
    /// shown, but must not take the player to the crash screen or block leaving the world.
    /// </summary>
    private bool SaveGame()
    {
        // Online the realm owns and saves the character (every minute and on leaving); nothing is
        // written locally, so an offline save of the same name is never touched.
        if (Online) return false;

        // Saving a dead character would store 0 HP at the death spot; finish the respawn first
        // (the XP penalty was already applied in TriggerDeath, so it can't be dodged by quitting).
        if (_isDead) Respawn();

        try
        {
            _player.CurrentRoomId = _currentRoom?.Id ?? _player.CurrentRoomId;
            Myria.Mono.Services.LocalSaveService.Save(_player);
            Myria.Mono.Services.WorldProgressService.Save(_player.Name, _discoveredWpRooms, _visitedFaces,
                                                          (_pos.X, _pos.Z));
            _autosaveTimer = AutosaveInterval;
            return true;
        }
        catch (Exception ex)
        {
            CrashLogService.Write("WorldScreen: saving character", ex);
            AddFloatText(L("mono.world.save_failed"), Theme.Error);
            return false;
        }
    }

    /// <summary>Window closed while in the world (ScreenManager forwards Game.Exiting).</summary>
    public override void OnAppExiting()
    {
        if (!Game1.Instance.IsInCrashState) SaveGame();
    }

    private void DrawSavedFlash(SpriteBatch sb)
    {
        if (_savedFlashTimer <= 0f) return;
        float alpha = MathHelper.Clamp(_savedFlashTimer / (SavedFlashTime * 0.4f), 0f, 1f);
        string msg = L("mono.world.saved");
        var sz = Assets.FontNormal.MeasureString(msg);
        Gfx.Text(sb, Assets.FontNormal, msg,
            new Vector2((_sw - sz.X) / 2f, _sh * 0.12f),
            new Color(100, 210, 120) * alpha);
    }

    // UI4: the inventory window (UI/InventoryOverlay, modelled on Myria.Wpf's) ─────────────────

    /// <summary>Runs what the inventory window asked for through the actions (offline the local rules,
    /// online the realm) and words a refusal in the window's banner.</summary>
    private void RunInventoryAction(Myria.Mono.UI.InventoryAction a)
    {
        var items = _player.Inventory.Items;
        switch (a.Kind)
        {
            case Myria.Mono.UI.InventoryActionKind.Equip when a.ItemIndex >= 0 && a.ItemIndex < items.Count:
                var item = items[a.ItemIndex];
                string name = WorldDataService.GetItemName(item);
                _runner.Run(_actions.EquipAsync(new ItemRef(item.Id, a.ItemIndex), a.Slot), r =>
                {
                    if (r.Success) { AddFloatText(LF("mono.world.equipped", name), new Color(120, 200, 120)); AudioService.Play(Sfx.Equip, 0.6f); }
                    else _inventoryWindow.Notify(GearRefusal(r.Reason, (item as EquipmentItem)?.RequiredLevel ?? 0));
                });
                break;
            case Myria.Mono.UI.InventoryActionKind.Unequip when a.Slot is { } slot:
                string worn = _player.InSlot(slot) is { } w ? WorldDataService.GetItemName(w) : "";
                _runner.Run(_actions.UnequipAsync(slot), r =>
                {
                    if (r.Success) { AddFloatText(LF("mono.world.unequipped", worn), Theme.ForegroundDim); AudioService.Play(Sfx.Equip, 0.5f, -0.2f); }
                    else _inventoryWindow.Notify(GearRefusal(r.Reason, 0));
                });
                break;
            case Myria.Mono.UI.InventoryActionKind.Use when a.ItemIndex >= 0 && a.ItemIndex < items.Count:
                var used = items[a.ItemIndex];
                _runner.Run(_actions.UseItemAsync(new ItemRef(used.Id, a.ItemIndex)), r =>
                {
                    if (!r.Success) _inventoryWindow.Notify(GearRefusal(r.Reason, 0));
                });
                break;
        }
    }

    private string GearRefusal(string? reason, int requiredLevel) => reason switch
    {
        "wrong_class"    => L("mono.inventory.wrong_class"),
        "level_too_low"  => LF("mono.inventory.level_too_low", requiredLevel),
        "wrong_slot"     => L("mono.inventory.wrong_slot"),
        "in_combat"      => L("mono.world.gear_in_combat"),
        "dead"           => L("mono.world.gear_dead"),
        "inventory_full" => L("mono.world.unequip_full"),
        "two_handed"     => L("mono.inventory.two_handed"),
        _                => L("mono.world.cannot_equip"),
    };

    private static Color RarityColor(string rarity) => rarity switch
    {
        Myria.Lib.Core.Systems.Enums.ItemRarity.Common    => new Color(180, 180, 180),
        Myria.Lib.Core.Systems.Enums.ItemRarity.Uncommon  => new Color(60,  180, 70),
        Myria.Lib.Core.Systems.Enums.ItemRarity.Rare      => new Color(60,  120, 210),
        Myria.Lib.Core.Systems.Enums.ItemRarity.Epic      => new Color(155, 60,  210),
        Myria.Lib.Core.Systems.Enums.ItemRarity.Unique    => new Color(210, 130, 40),
        Myria.Lib.Core.Systems.Enums.ItemRarity.Legendary => new Color(210, 155, 30),
        Myria.Lib.Core.Systems.Enums.ItemRarity.Godly     => new Color(210, 210, 70),
        _                                           => Color.White,
    };

    private void AddFloatText(string msg, Color color, float x = -1f, float y = -1f)
    {
        float fx = x < 0f ? _sw * 0.5f : x;
        // The same message again while it's still fresh (e.g. "not enough mana" on every key
        // press): restart that one instead of stacking copies.
        int same = _floatTexts.FindIndex(f => f.Msg == msg && f.Timer > FloatTextTime * 0.5f);
        if (same >= 0) { _floatTexts[same] = _floatTexts[same] with { Timer = FloatTextTime }; return; }
        // Messages stack downward from above the character (below the target frame), so they
        // never cover the character or the fight.
        int onScreen = _floatTexts.Count(f => f.World is null);
        float fy = y < 0f ? Math.Max(170f, _sh * 0.2f) + onScreen * Assets.FontNormal.LineSpacing : y;
        _floatTexts.Add(new FloatText(msg, color, FloatTextTime, fx, fy));
    }

    /// <summary>A combat number rising over a spot in the world (a monster's or the player's head),
    /// nudged sideways a little so quick hits don't sit on top of each other.</summary>
    private void AddWorldText(string msg, Color color, Vector3 world)
    {
        float nudge = (Random.Shared.NextSingle() - 0.5f) * 0.8f;
        _floatTexts.Add(new FloatText(msg, color, FloatTextTime, nudge, 0f, world));
    }

    private Vector3 HeadOf(WorldMonster m) => m.Position + Vector3.Up * ((m.Avatar?.Height ?? 1.8f) + 0.3f);
    private Vector3 PlayerHead => _pos + Vector3.Up * ((_playerAvatar?.Height ?? 1.85f) + 0.3f);

    private void ShowInfo(string msg, Color color)
    {
        _infoMessage  = msg;
        _infoMsgColor = color;
        _infoMsgTimer = InfoMsgTime;
    }

    private void ShowQuestMsg(string msg, Color color)
    {
        string safe    = WorldDataService.AsciiSafe(msg);
        _questMsg      = safe;
        _questMsgTimer = QuestMsgTime;
        ShowInfo(safe, color);
    }

    // ── Layout helpers ────────────────────────────────────────────────────────

    private void ComputeSkillBarBounds()
    {
        const int slotSz = 62, gap = 4;
        int count = Math.Min(_player.Skills.Count, 9);
        if (count == 0) { _skillBarBounds = Rectangle.Empty; return; }
        int barW = count * (slotSz + gap) - gap;
        int barX = (_sw - barW) / 2;
        int barY = _sh - slotSz - 38;
        _skillBarBounds = new Rectangle(barX - 8, barY - 4, barW + 16, slotSz + 8);
    }

    // ── Geometry ──────────────────────────────────────────────────────────────

    private void BuildCharacterMesh()
    {
        var verts = new List<VertexPositionColorTexture>();
        var idx   = new List<int>();

        MeshBuilder.AddBox(verts, idx,
            new Vector3(-0.3f, 0f,    -0.2f),
            new Vector3( 0.3f, 1.4f,   0.2f),
            new Color(60, 90, 150), new Color(35, 60, 110));

        MeshBuilder.AddBox(verts, idx,
            new Vector3(-0.2f, 1.4f,  -0.2f),
            new Vector3( 0.2f, 1.85f,  0.2f),
            new Color(220, 175, 135), new Color(180, 140, 105));

        _playerVerts = [.. verts];
        _playerIdx   = [.. idx];

        // Other players (P3): the same shape (same indices) with a green tunic, so you can tell
        // yourself apart in a crowd.
        var others = new List<VertexPositionColorTexture>();
        var unusedIdx = new List<int>();
        MeshBuilder.AddBox(others, unusedIdx,
            new Vector3(-0.3f, 0f,    -0.2f),
            new Vector3( 0.3f, 1.4f,   0.2f),
            new Color(60, 140, 85), new Color(35, 95, 55));
        MeshBuilder.AddBox(others, unusedIdx,
            new Vector3(-0.2f, 1.4f,  -0.2f),
            new Vector3( 0.2f, 1.85f,  0.2f),
            new Color(220, 175, 135), new Color(180, 140, 105));
        _otherPlayerVerts = [.. others];
    }
}
