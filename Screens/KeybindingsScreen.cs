using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Myria.Mono.Services;
using Myria.Mono.UI;

namespace Myria.Mono.Screens;

/// <summary>
/// FG4 — remaps Myria.Mono.Services.MonoKeybindings, mirroring Wpf's Page_Keybindings: click a
/// row's key box to "listen", press any non-modifier key to bind it, Escape cancels. Each change
/// autosaves immediately, same as Wpf (no separate Apply step — there's nothing to preview).
/// </summary>
public class KeybindingsScreen : Screen
{
    private sealed record Row(string Label, Func<string> Get, Action<string> Set, string Default);

    private static readonly Keys[] ModifierKeys =
    {
        Keys.LeftShift, Keys.RightShift,
        Keys.LeftControl, Keys.RightControl,
        Keys.LeftAlt, Keys.RightAlt,
    };

    // ── Layout ────────────────────────────────────────────────────────────────
    private int _sw, _sh;
    private const int PanW = 640, PanH = 560;
    private int _px, _py;
    private const int RowH = 34;
    private const int ListTop = 70;
    private const int ListBottom = PanH - 76;
    private int MaxVisible => Math.Max(1, (ListBottom - ListTop) / RowH);

    private List<Row> _rows = new();
    private int _listeningIndex = -1;
    private int _scroll;

    private MouseState    _prevMouse;
    private KeyboardState _prevKb;

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    public override void LoadContent()
    {
        Reposition();
        BuildRows();
    }

    public override void OnEnter()
    {
        Reposition();
        Game1.Instance.IsMouseVisible = true;
        _prevMouse = Mouse.GetState();
        _listeningIndex = -1;
    }

    private void Reposition()
    {
        var vp = ScreenManager.Instance.GraphicsDevice.Viewport;
        _sw = vp.Width;
        _sh = vp.Height;
        _px = (_sw - PanW) / 2;
        _py = (_sh - PanH) / 2;
    }

    private void BuildRows()
    {
        var kb = SettingsService.Current.Keybindings;
        string L(string key) => WorldDataService.Localize(key);
        string Slot(int n) => string.Format(L("mono.keybindings.action.skill_slot"), n);

        _rows = new List<Row>
        {
            new(L("mono.keybindings.action.move_forward"),      () => kb.MoveForward,      v => kb.MoveForward = v,      "W"),
            new(L("mono.keybindings.action.move_backward"),     () => kb.MoveBackward,     v => kb.MoveBackward = v,     "S"),
            new(L("mono.keybindings.action.move_left"),         () => kb.MoveLeft,         v => kb.MoveLeft = v,         "A"),
            new(L("mono.keybindings.action.move_right"),        () => kb.MoveRight,        v => kb.MoveRight = v,        "D"),
            new(L("mono.keybindings.action.interact"),          () => kb.Interact,         v => kb.Interact = v,         "F"),
            new(L("mono.keybindings.action.gather"),            () => kb.Gather,           v => kb.Gather = v,           "G"),
            new(L("mono.keybindings.action.toggle_inventory"),  () => kb.ToggleInventory,  v => kb.ToggleInventory = v,  "I"),
            new(L("mono.keybindings.action.quick_save"),        () => kb.QuickSave,        v => kb.QuickSave = v,        "F5"),
            new(L("mono.keybindings.action.respawn"),           () => kb.Respawn,          v => kb.Respawn = v,          "R"),
            new(L("mono.keybindings.action.select_target"),     () => kb.SelectTarget,     v => kb.SelectTarget = v,     "Tab"),
            new(L("mono.keybindings.action.quest_log"),         () => kb.OpenQuestLog,     v => kb.OpenQuestLog = v,     "J"),
            new(L("mono.keybindings.action.map"),               () => kb.OpenMap,          v => kb.OpenMap = v,          "M"),
            new(L("mono.keybindings.action.character"),         () => kb.OpenCharacter,    v => kb.OpenCharacter = v,    "C"),
            new(L("mono.keybindings.action.jobs"),              () => kb.OpenJobs,         v => kb.OpenJobs = v,         "K"),
            new(L("mono.keybindings.action.social"),            () => kb.OpenSocial,       v => kb.OpenSocial = v,       "O"),
            new(L("mono.keybindings.action.skills"),            () => kb.OpenSkills,       v => kb.OpenSkills = v,       "P"),
            new(Slot(1), () => kb.SkillSlot1, v => kb.SkillSlot1 = v, "D1"),
            new(Slot(2), () => kb.SkillSlot2, v => kb.SkillSlot2 = v, "D2"),
            new(Slot(3), () => kb.SkillSlot3, v => kb.SkillSlot3 = v, "D3"),
            new(Slot(4), () => kb.SkillSlot4, v => kb.SkillSlot4 = v, "D4"),
            new(Slot(5), () => kb.SkillSlot5, v => kb.SkillSlot5 = v, "D5"),
            new(Slot(6), () => kb.SkillSlot6, v => kb.SkillSlot6 = v, "D6"),
            new(Slot(7), () => kb.SkillSlot7, v => kb.SkillSlot7 = v, "D7"),
            new(Slot(8), () => kb.SkillSlot8, v => kb.SkillSlot8 = v, "D8"),
            new(Slot(9), () => kb.SkillSlot9, v => kb.SkillSlot9 = v, "D9"),
            new(Slot(10), () => kb.SkillSlot10, v => kb.SkillSlot10 = v, "D0"),
            new(Slot(11), () => kb.SkillSlot11, v => kb.SkillSlot11 = v, "OemMinus"),
            new(Slot(12), () => kb.SkillSlot12, v => kb.SkillSlot12 = v, "OemPlus"),
        };
    }

    // ── Update ────────────────────────────────────────────────────────────────

    public override void Update(GameTime gt)
    {
        var kb = Keyboard.GetState();
        var ms = Mouse.GetState();

        if (_listeningIndex >= 0)
        {
            if (WasKeyJustPressed(kb, Keys.Escape)) { _listeningIndex = -1; _prevKb = kb; return; }

            foreach (var key in kb.GetPressedKeys())
            {
                if (_prevKb.IsKeyDown(key)) continue;   // only a fresh press
                if (Array.IndexOf(ModifierKeys, key) >= 0) continue;

                _rows[_listeningIndex].Set(key.ToString());
                SettingsService.Save();
                _listeningIndex = -1;
                break;
            }

            _prevKb = kb;
            return;   // block everything else while capturing
        }

        if (WasKeyJustPressed(kb, Keys.Escape)) { ScreenManager.Instance.GoBack(); _prevKb = kb; return; }

        int wheel = ms.ScrollWheelValue - _prevMouse.ScrollWheelValue;
        if (wheel != 0)
            _scroll = Math.Clamp(_scroll - wheel / 120, 0, Math.Max(0, _rows.Count - MaxVisible));

        bool clicked = ms.LeftButton == ButtonState.Released
                    && _prevMouse.LeftButton == ButtonState.Pressed;

        if (clicked)
        {
            var pos = ms.Position;

            for (int i = 0; i < MaxVisible && i + _scroll < _rows.Count; i++)
            {
                int rowIdx = i + _scroll;
                if (KeyBoxRect(i).Contains(pos))
                {
                    _listeningIndex = _listeningIndex == rowIdx ? -1 : rowIdx;
                    break;
                }
                if (ResetRowRect(i).Contains(pos))
                {
                    _rows[rowIdx].Set(_rows[rowIdx].Default);
                    SettingsService.Save();
                    break;
                }
            }

            if (ResetAllRect().Contains(pos))
            {
                foreach (var row in _rows) row.Set(row.Default);
                SettingsService.Save();
            }

            if (BackRect().Contains(pos))
                ScreenManager.Instance.GoBack();
        }

        _prevMouse = ms;
        _prevKb    = kb;
    }

    // ── Draw ──────────────────────────────────────────────────────────────────

    public override void Draw(SpriteBatch sb)
    {
        ScreenManager.Instance.GraphicsDevice.Clear(Theme.Background);
        sb.Begin();

        Gfx.Rect(sb, _px, _py, PanW, PanH, Theme.PanelBg);
        Gfx.Border(sb, new Rectangle(_px, _py, PanW, PanH), Theme.Gold);

        string title = WorldDataService.Localize("mono.keybindings.title");
        var tSz = Assets.FontMedium.MeasureString(title);
        Gfx.Text(sb, Assets.FontMedium, title,
            new Vector2(_px + (PanW - tSz.X) / 2f, _py + 12), Theme.GoldSoft);

        for (int i = 0; i < MaxVisible && i + _scroll < _rows.Count; i++)
        {
            int rowIdx = i + _scroll;
            var row    = _rows[rowIdx];
            int y      = _py + ListTop + i * RowH;

            var lSz = Assets.FontNormal.MeasureString(row.Label);
            Gfx.Text(sb, Assets.FontNormal, row.Label,
                new Vector2(_px + 24, y + (RowH - lSz.Y) / 2f), Theme.Foreground);

            var keyR = KeyBoxRect(i);
            bool listening = rowIdx == _listeningIndex;
            Gfx.Rect(sb, keyR, listening ? Theme.BlueActive : Theme.PanelDark);
            Gfx.Border(sb, keyR, Theme.Gold * 0.7f);
            Gfx.TextCentered(sb, Assets.FontNormal,
                listening ? WorldDataService.Localize("mono.keybindings.listening") : Myria.Mono.UI.ShortcutBar.KeyName(row.Get()), keyR,
                listening ? Theme.GoldSoft : Theme.Foreground);

            var resetR = ResetRowRect(i);
            Gfx.Rect(sb, resetR, Theme.PanelDark);
            Gfx.Border(sb, resetR, Theme.Gold * 0.5f);
            Gfx.TextCentered(sb, Assets.FontSmall, WorldDataService.Localize("mono.keybindings.reset"), resetR, Theme.ForegroundDim);
        }

        if (_rows.Count > MaxVisible)
        {
            string sc = $"{_scroll + 1}-{Math.Min(_scroll + MaxVisible, _rows.Count)}/{_rows.Count}";
            var scSz = Assets.FontSmall.MeasureString(sc);
            Gfx.Text(sb, Assets.FontSmall, sc,
                new Vector2(_px + PanW - 24 - scSz.X, _py + ListTop - 20), Theme.ForegroundDim);
        }

        Gfx.Rect(sb, _px + 20, _py + PanH - 84, PanW - 40, 1, Theme.Gold * 0.3f);
        DrawActionButton(sb, ResetAllRect(), WorldDataService.Localize("mono.keybindings.reset_all"), active: true);
        DrawActionButton(sb, BackRect(),     WorldDataService.Localize("mono.keybindings.back"),      active: true);

        Gfx.Text(sb, Assets.FontSmall,
            WorldDataService.Localize("mono.keybindings.hint"),
            new Vector2(_px + 14, _py + PanH - 24), Theme.ForegroundDim);

        sb.End();
    }

    private static void DrawActionButton(SpriteBatch sb, Rectangle r, string label, bool active)
    {
        float a = active ? 1f : 0.3f;
        Gfx.Rect(sb, r, Theme.PanelDark * a);
        Gfx.Border(sb, r, Theme.Gold * a);
        Gfx.TextCentered(sb, Assets.FontNormal, label, r, Theme.GoldSoft * a);
    }

    // ── Rectangle helpers ─────────────────────────────────────────────────────

    private Rectangle KeyBoxRect(int visibleIndex) =>
        new(_px + PanW - 230, _py + ListTop + visibleIndex * RowH + 2, 140, RowH - 6);

    private Rectangle ResetRowRect(int visibleIndex) =>
        new(_px + PanW - 80, _py + ListTop + visibleIndex * RowH + 2, 56, RowH - 6);

    private Rectangle ResetAllRect() => new(_px + 24,         _py + PanH - 66, 240, 48);
    private Rectangle BackRect()     => new(_px + PanW - 264, _py + PanH - 66, 240, 48);

    private bool WasKeyJustPressed(KeyboardState current, Keys key)
        => current.IsKeyDown(key) && !_prevKb.IsKeyDown(key);
}
