using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Myria.Lib.Core.Models;
using Myria.Mono.Services;
using Myria.Mono.UI;

namespace Myria.Mono.Screens;

/// <summary>
/// SV5: the characters on the joined Mono realm (<see cref="ServerApiService.Characters"/>), shown
/// after joining it in <see cref="RealmSelectScreen"/>. New opens <see cref="CharacterCreationScreen"/>
/// in online mode (the realm builds the character); Delete asks the realm; Play enters the realm's
/// world (P2, through <see cref="LoadingScreen.Online"/>). Requests run as Tasks polled from <see cref="Update"/>, like the
/// other online screens.
/// </summary>
public class OnlineCharacterSelectScreen : Screen
{
    // ── Layout (same as the offline CharacterSelectScreen) ────────────────────
    private int _sw, _sh;
    private const int PanW = 800, PanH = 580;
    private int _px, _py;

    private const int CardH      = 68;
    private const int CardGap    = 6;
    private const int ListX      = 30;
    private const int ListW      = PanW - 60;
    private const int ListTopY   = 92;
    private const int MaxVisible = 5;

    // ── State ─────────────────────────────────────────────────────────────────
    private IReadOnlyList<RealmCharacter> _characters = [];
    private int  _selected = -1;
    private int  _scroll;
    private bool _confirmDelete;
    private bool _loaded;

    private Task<RealmCallResult>? _deleteTask;
    private Task<RealmJoinResult>? _refreshTask;
    private string? _deleting;

    private string _message = "";
    private Color  _messageColor = Theme.Error;

    private MouseState    _prevMouse;
    private KeyboardState _prevKb;

    /// <summary>A message for the next time this screen appears: why the world was left (kicked,
    /// connection lost) or why entering it failed. Set by the screens on top of it before going back.</summary>
    public static string? PendingNotice { get; set; }

    private bool Busy => _deleteTask is not null || _refreshTask is not null;
    private bool CanCreate => _characters.Count < UserAccount.MaxCharacters;

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    public override void LoadContent() => Reposition();

    public override void OnEnter()
    {
        Reposition();
        Game1.Instance.IsMouseVisible = true;
        _prevMouse = Mouse.GetState();
        _prevKb    = Keyboard.GetState();
        Reload(keepName: _selected >= 0 && _selected < _characters.Count ? _characters[_selected].Name : null);
        if (PendingNotice is { } notice)
        {
            PendingNotice = null;
            ShowError(notice);
        }
    }

    private void Reposition()
    {
        var vp = ScreenManager.Instance.GraphicsDevice.Viewport;
        _sw = vp.Width;
        _sh = vp.Height;
        _px = (_sw - PanW) / 2;
        _py = Math.Max(8, (_sh - PanH) / 2);
    }

    /// <summary>Re-reads the list from ServerApiService (kept up to date by create and delete),
    /// keeping the selection on <paramref name="keepName"/> if it's still there. When the list grew
    /// since the last look (back from creating one), the new character is selected: it's appended.</summary>
    private void Reload(string? keepName)
    {
        int before = _characters.Count;
        bool grew = _loaded && ServerApiService.Characters.Count > before;
        _loaded = true;
        _characters = ServerApiService.Characters;
        if (grew)
            _selected = _characters.Count - 1;
        else
        {
            _selected = keepName is null ? -1 : FindIndex(keepName);
            if (_selected < 0) _selected = _characters.Count > 0 ? 0 : -1;
        }
        _confirmDelete = false;
        ClampScroll();
    }

    private int FindIndex(string name)
    {
        for (int i = 0; i < _characters.Count; i++)
            if (_characters[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    // ── Update ────────────────────────────────────────────────────────────────

    public override void Update(GameTime gt)
    {
        var kb = Keyboard.GetState();
        var ms = Mouse.GetState();

        PollTasks();

        if (!Busy)
        {
            if (Pressed(kb, Keys.Escape))
            {
                if (_confirmDelete) _confirmDelete = false;
                else { ScreenManager.Instance.GoBack(); _prevKb = kb; return; }
            }
            if (!_confirmDelete)
            {
                if (Pressed(kb, Keys.F5)) Refresh();
                if (Pressed(kb, Keys.Up)   && _selected > 0)                     { _selected--; ClampScroll(); }
                if (Pressed(kb, Keys.Down) && _selected < _characters.Count - 1) { _selected++; ClampScroll(); }
                if (Pressed(kb, Keys.Delete) && _selected >= 0) PromptDelete();
                if (Pressed(kb, Keys.Enter)  && _selected >= 0) Play();
            }

            int wheel = ms.ScrollWheelValue - _prevMouse.ScrollWheelValue;
            if (wheel != 0 && !_confirmDelete) Scroll(wheel > 0 ? -1 : 1);

            bool clicked = ms.LeftButton == ButtonState.Released && _prevMouse.LeftButton == ButtonState.Pressed;
            if (clicked) HandleClick(ms.Position);
        }

        _prevMouse = ms;
        _prevKb    = kb;
    }

    private void PollTasks()
    {
        if (_deleteTask is { IsCompleted: true })
        {
            var result = _deleteTask.GetAwaiter().GetResult();
            string name = _deleting!;
            _deleteTask = null;
            _deleting   = null;
            OnDeleted(name, result);
        }

        if (_refreshTask is { IsCompleted: true })
        {
            var result = _refreshTask.GetAwaiter().GetResult();
            _refreshTask = null;
            if (result == RealmJoinResult.Success)
                Reload(_selected >= 0 && _selected < _characters.Count ? _characters[_selected].Name : null);
            else if (result == RealmJoinResult.Unauthorized)
                BackToLogin();
            else
                ShowError(LF("mono.realm.join_failed", ServerApiService.CurrentRealm?.Name ?? ""));
        }
    }

    private void OnDeleted(string name, RealmCallResult result)
    {
        switch (result)
        {
            case RealmCallResult.Success:
                Reload(keepName: null);
                ShowInfo(LF("mono.online.deleted", name));
                break;
            case RealmCallResult.Unauthorized:
                BackToLogin();
                break;
            default:
                ShowError(LF(RealmCharacterMessages.DeleteErrorKey(result, ServerApiService.LastErrorCode), name));
                break;
        }
    }

    private void HandleClick(Point pos)
    {
        if (_confirmDelete)
        {
            if (ConfirmYesRect().Contains(pos)) DoDelete();
            else if (ConfirmNoRect().Contains(pos)) _confirmDelete = false;
            return;
        }

        for (int vi = 0; vi < MaxVisible; vi++)
        {
            int ci = vi + _scroll;
            if (ci >= _characters.Count) break;
            if (!CardRect(vi).Contains(pos)) continue;
            if (_selected == ci) Play();   // second click on the selected card plays
            else _selected = ci;
            return;
        }

        if (UpArrowRect().Contains(pos))   Scroll(-1);
        if (DownArrowRect().Contains(pos)) Scroll(1);
        if (NewRect().Contains(pos))       GoCreate();
        if (DeleteRect().Contains(pos) && _selected >= 0) PromptDelete();
        if (BackRect().Contains(pos))      ScreenManager.Instance.GoBack();
        if (PlayRect().Contains(pos) && _selected >= 0) Play();
    }

    // ── Actions ───────────────────────────────────────────────────────────────

    /// <summary>Enters the realm's world with the selected character (P2): the loading screen loads
    /// the game data, opens the game connection and enters.</summary>
    private void Play()
    {
        if (Busy || _selected < 0 || _selected >= _characters.Count) return;
        _message = "";
        ScreenManager.Instance.Navigate(LoadingScreen.Online(_characters[_selected].Name));
    }

    private void GoCreate()
    {
        if (!CanCreate) { ShowError(L("mono.online.err.too_many")); return; }
        _message = "";
        ScreenManager.Instance.Navigate(new CharacterCreationScreen(online: true));
    }

    private void PromptDelete()
    {
        if (_selected < 0 || _selected >= _characters.Count) return;
        _message = "";
        _confirmDelete = true;
    }

    private void DoDelete()
    {
        _confirmDelete = false;
        if (_selected < 0 || _selected >= _characters.Count) return;
        _deleting   = _characters[_selected].Name;
        _deleteTask = ServerApiService.DeleteCharacterAsync(_deleting);
    }

    /// <summary>Joins the realm again, which re-reads the character list from it.</summary>
    private void Refresh()
    {
        if (Busy || ServerApiService.CurrentRealm is not { } realm) return;
        _message = "";
        _refreshTask = ServerApiService.JoinRealmAsync(realm);
    }

    private void BackToLogin()
    {
        // Almost always an expired token: the only fix is a fresh login.
        string realm = ServerApiService.CurrentRealm?.Name ?? "";
        ServerApiService.Logout();
        ScreenManager.Instance.NavigateReplace(new LoginScreen(isLogin: true, notice: LF("mono.realm.unauthorized", realm)));
    }

    private void ShowError(string text) { _message = text; _messageColor = Theme.Error; }
    private void ShowInfo(string text)  { _message = text; _messageColor = Theme.GoldSoft; }

    private void Scroll(int delta)
        => _scroll = Math.Clamp(_scroll + delta, 0, Math.Max(0, _characters.Count - MaxVisible));

    private void ClampScroll()
    {
        if (_selected >= 0)
        {
            if (_selected < _scroll) _scroll = _selected;
            if (_selected >= _scroll + MaxVisible) _scroll = _selected - MaxVisible + 1;
        }
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, _characters.Count - MaxVisible));
    }

    private bool Pressed(KeyboardState kb, Keys key) => kb.IsKeyDown(key) && !_prevKb.IsKeyDown(key);

    // ── Draw ──────────────────────────────────────────────────────────────────

    public override void Draw(SpriteBatch sb)
    {
        ScreenManager.Instance.GraphicsDevice.Clear(Theme.Background);
        sb.Begin();

        Gfx.Rect(sb, _px, _py, PanW, PanH, Theme.PanelBg);
        Gfx.Border(sb, new Rectangle(_px, _py, PanW, PanH), Theme.Gold);

        string title = L("mono.select.title");
        var tSz = Assets.FontMedium.MeasureString(title);
        Gfx.Text(sb, Assets.FontMedium, title, new Vector2(_px + (PanW - tSz.X) / 2f, _py + 10), Theme.GoldSoft);
        Gfx.Rect(sb, _px + 20, _py + 50, PanW - 40, 1, Theme.Gold * 0.4f);

        // Realm and slots
        string sub = LF("mono.online.subtitle", ServerApiService.CurrentRealm?.Name ?? "",
                        _characters.Count, UserAccount.MaxCharacters);
        Gfx.Text(sb, Assets.FontSmall, sub, new Vector2(_px + ListX, _py + 60), Theme.ForegroundDim);

        if (_refreshTask is not null)
            DrawCentered(sb, L("mono.online.loading"), Theme.ForegroundDim);
        else if (_characters.Count == 0)
            DrawCentered(sb, L("mono.online.empty"), Theme.ForegroundDim);
        else
        {
            for (int vi = 0; vi < MaxVisible; vi++)
            {
                int ci = vi + _scroll;
                if (ci >= _characters.Count) break;
                DrawCard(sb, vi, _characters[ci], ci == _selected);
            }
            if (_scroll > 0) DrawArrow(sb, UpArrowRect(), "^");
            if (_scroll + MaxVisible < _characters.Count) DrawArrow(sb, DownArrowRect(), "v");
        }

        // Status line above the buttons: busy, result, or why Play is off.
        int msgY = _py + PanH - 78 - 10 - Assets.FontSmall.LineSpacing;
        string status; Color statusColor;
        if (_deleting is not null)    { status = LF("mono.online.deleting", _deleting); statusColor = Theme.GoldSoft; }
        else if (_message.Length > 0) { status = _message; statusColor = _messageColor; }
        else                          { status = ""; statusColor = Theme.ForegroundDim; }
        Gfx.Text(sb, Assets.FontSmall, Assets.SafeString(status), new Vector2(_px + ListX, msgY), statusColor);

        Gfx.Rect(sb, _px + 20, _py + PanH - 78, PanW - 40, 1, Theme.Gold * 0.3f);
        DrawButton(sb, PlayRect(),   L("mono.select.play"),   !Busy && _selected >= 0);
        DrawButton(sb, NewRect(),    L("mono.select.new"),    !Busy && CanCreate);
        DrawButton(sb, DeleteRect(), L("mono.select.delete"), !Busy && _selected >= 0);
        DrawButton(sb, BackRect(),   L("mono.realm.back"),    !Busy);

        if (_confirmDelete) DrawConfirmDelete(sb);

        Gfx.Text(sb, Assets.FontSmall, L("mono.online.hint"), new Vector2(_px + 14, _py + PanH - 20), Theme.ForegroundDim);

        sb.End();
    }

    private void DrawCard(SpriteBatch sb, int visualIdx, RealmCharacter ch, bool sel)
    {
        var r = CardRect(visualIdx);
        Gfx.Rect(sb, r, sel ? Theme.BlueActive : Theme.PanelDark);
        Gfx.Border(sb, r, sel ? Theme.Gold : Theme.Gold * 0.25f);
        if (sel) Gfx.Rect(sb, r.X, r.Y, 4, r.Height, Theme.Gold);

        Gfx.Text(sb, Assets.FontNormal, ch.Name, new Vector2(r.X + 14, r.Y + 10), sel ? Theme.GoldSoft : Theme.Foreground);
        Gfx.Text(sb, Assets.FontSmall, LF("mono.select.level_line", ch.Level, ch.Race, ch.Class),
            new Vector2(r.X + 14, r.Y + 36), Theme.ForegroundDim);

        string lvl = LF("mono.select.level_badge", ch.Level);
        var lvSz = Assets.FontNormal.MeasureString(lvl);
        Gfx.Text(sb, Assets.FontNormal, lvl, new Vector2(r.Right - lvSz.X - 14, r.Y + (CardH - lvSz.Y) / 2f),
            sel ? Theme.Gold : Theme.ForegroundDim);
    }

    private void DrawConfirmDelete(SpriteBatch sb)
    {
        Gfx.Rect(sb, _px, _py, PanW, PanH, new Color(0, 0, 0, 160));

        var d = ConfirmRect();
        Gfx.Rect(sb, d, Theme.PanelBg);
        Gfx.Border(sb, d, new Color(200, 80, 80));

        string msg = LF("mono.online.confirm_delete", _characters[_selected].Name);
        var mSz = Assets.FontSmall.MeasureString(Assets.SafeString(msg));
        Gfx.Text(sb, Assets.FontSmall, msg, new Vector2(d.X + (d.Width - mSz.X) / 2f, d.Y + 20), Theme.Foreground);

        DrawButton(sb, ConfirmYesRect(), L("mono.select.delete"), true);
        DrawButton(sb, ConfirmNoRect(),  L("mono.common.cancel"), true);
    }

    private void DrawCentered(SpriteBatch sb, string text, Color c)
    {
        var sz = Assets.FontNormal.MeasureString(Assets.SafeString(text));
        Gfx.Text(sb, Assets.FontNormal, text, new Vector2(_px + (PanW - sz.X) / 2f, _py + ListTopY + 60), c);
    }

    private static void DrawButton(SpriteBatch sb, Rectangle r, string label, bool enabled)
    {
        float a = enabled ? 1f : 0.3f;
        Gfx.Rect(sb, r, Theme.PanelDark * a);
        Gfx.Border(sb, r, Theme.Gold * a);
        Gfx.TextCentered(sb, Assets.FontNormal, label, r, Theme.GoldSoft * a);
    }

    private static void DrawArrow(SpriteBatch sb, Rectangle r, string arrow)
    {
        Gfx.Rect(sb, r, Theme.PanelDark);
        Gfx.Border(sb, r, Theme.Gold * 0.4f);
        Gfx.TextCentered(sb, Assets.FontNormal, arrow, r, Theme.ForegroundDim);
    }

    private static string L(string key) => WorldDataService.Localize(key);
    private static string LF(string key, params object[] args) => WorldDataService.LocalizeFormat(key, args);

    // ── Rectangles ────────────────────────────────────────────────────────────

    private Rectangle CardRect(int visualIdx) =>
        new(_px + ListX, _py + ListTopY + visualIdx * (CardH + CardGap), ListW - 40, CardH);

    private Rectangle UpArrowRect()   => new(_px + PanW - 60, _py + ListTopY, 30, 24);
    private Rectangle DownArrowRect() => new(_px + PanW - 60, _py + ListTopY + MaxVisible * (CardH + CardGap) - CardGap - 24, 30, 24);

    private int BtnY => _py + PanH - 68;
    private const int BtnH = 52, BtnW = 170, BtnGap = 10;

    private Rectangle PlayRect()   => new(_px + 30,                     BtnY, BtnW, BtnH);
    private Rectangle NewRect()    => new(_px + 30 + (BtnW + BtnGap),   BtnY, BtnW, BtnH);
    private Rectangle DeleteRect() => new(_px + 30 + 2 * (BtnW + BtnGap), BtnY, BtnW, BtnH);
    private Rectangle BackRect()   => new(_px + 30 + 3 * (BtnW + BtnGap), BtnY, BtnW, BtnH);

    private Rectangle ConfirmRect()    => new(_px + (PanW - 420) / 2, _py + (PanH - 130) / 2, 420, 130);
    private Rectangle ConfirmYesRect() => new(ConfirmRect().X + 20,  ConfirmRect().Y + 66, 180, 44);
    private Rectangle ConfirmNoRect()  => new(ConfirmRect().X + 220, ConfirmRect().Y + 66, 180, 44);
}
