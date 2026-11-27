using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Myria.Mono.Services;
using Myria.Mono.UI;

namespace Myria.Mono.Screens;

/// <summary>
/// SV3 — lists the auth server's realms with live online/population status (mirrors Wpf's
/// Page_LobbySelection) and joins the chosen one via <see cref="ServerApiService.JoinRealmAsync"/>.
/// Requests run as Tasks polled from <see cref="Update"/>, like <see cref="LoginScreen"/>.
/// On success it moves on to that realm's characters (<see cref="OnlineCharacterSelectScreen"/>, SV5).
/// </summary>
public class RealmSelectScreen : Screen
{
    // ── Layout ────────────────────────────────────────────────────────────────
    private int _sw, _sh;
    private const int PanW = 640, PanH = 540;
    private int _px, _py;

    private const int CardH      = 60;
    private const int CardGap    = 6;
    private const int ListX      = 30;
    private const int ListW      = PanW - 60;
    private const int ListTopY   = 70;
    private const int MaxVisible = 5;

    // ── State ─────────────────────────────────────────────────────────────────
    private List<RealmInfo> _realms = new();
    private int  _selected = -1;
    private int  _scroll;
    private bool _loadFailed;

    private Task<List<RealmInfo>?>? _loadTask;
    private Task<RealmJoinResult>?  _joinTask;
    private RealmInfo? _joining;

    private string _message = "";
    private string _detail  = "";

    private MouseState    _prevMouse;
    private KeyboardState _prevKb;

    private bool Busy => _loadTask is not null || _joinTask is not null;

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    public override void LoadContent() => Reposition();

    public override void OnEnter()
    {
        Reposition();
        Game1.Instance.IsMouseVisible = true;
        _prevMouse = Mouse.GetState();
        _prevKb    = Keyboard.GetState();
        StartLoad();
    }

    private void Reposition()
    {
        var vp = ScreenManager.Instance.GraphicsDevice.Viewport;
        _sw = vp.Width;
        _sh = vp.Height;
        _px = (_sw - PanW) / 2;
        _py = Math.Max(8, (_sh - PanH) / 2);
    }

    private void StartLoad()
    {
        if (Busy) return;
        _message = _detail = "";
        _loadFailed = false;
        _loadTask = ServerApiService.GetRealmsAsync();
    }

    // ── Update ────────────────────────────────────────────────────────────────

    public override void Update(GameTime gt)
    {
        var kb = Keyboard.GetState();
        var ms = Mouse.GetState();

        PollTasks();

        if (!Busy)
        {
            if (Pressed(kb, Keys.Escape)) { ScreenManager.Instance.GoBack(); _prevKb = kb; return; }
            if (Pressed(kb, Keys.F5)) StartLoad();
            if (Pressed(kb, Keys.Up)   && _selected > 0)                 { _selected--; ClampScroll(); }
            if (Pressed(kb, Keys.Down) && _selected < _realms.Count - 1) { _selected++; ClampScroll(); }
            if (Pressed(kb, Keys.Enter)) Join();

            int wheel = ms.ScrollWheelValue - _prevMouse.ScrollWheelValue;
            if (wheel != 0) Scroll(wheel > 0 ? -1 : 1);

            bool clicked = ms.LeftButton == ButtonState.Released && _prevMouse.LeftButton == ButtonState.Pressed;
            if (clicked) HandleClick(ms.Position);
        }

        _prevMouse = ms;
        _prevKb    = kb;
    }

    private void PollTasks()
    {
        if (_loadTask is { IsCompleted: true })
        {
            // GetRealmsAsync catches everything; a null result means the directory fetch failed.
            var realms = _loadTask.GetAwaiter().GetResult();
            _loadTask = null;
            OnRealmsLoaded(realms);
        }

        if (_joinTask is { IsCompleted: true })
        {
            var result = _joinTask.GetAwaiter().GetResult();
            var realm  = _joining!;
            _joinTask = null;
            _joining  = null;
            OnJoined(realm, result);
        }
    }

    private void OnRealmsLoaded(List<RealmInfo>? realms)
    {
        string? previouslySelectedId = _selected >= 0 && _selected < _realms.Count ? _realms[_selected].Id : null;

        _loadFailed = realms is null;
        _realms = realms ?? new();
        if (_loadFailed)
        {
            _message = L("mono.realm.load_failed");
            _detail  = ServerApiService.LastError ?? "";
        }

        // Keep the selection across a refresh; otherwise prefer the realm last joined, then
        // the first one that can actually be joined.
        string? preferId = previouslySelectedId ?? SettingsService.Current.LastRealmId;
        _selected = _realms.FindIndex(r => r.Id == preferId);
        if (_selected < 0) _selected = _realms.FindIndex(CanJoin);
        if (_selected < 0 && _realms.Count > 0) _selected = 0;
        _scroll = 0;
        ClampScroll();
    }

    private void OnJoined(RealmInfo realm, RealmJoinResult result)
    {
        switch (result)
        {
            case RealmJoinResult.Success:
                SettingsService.Current.LastRealmId = realm.Id;
                try { SettingsService.Save(); }
                catch (Exception ex) { CrashLogService.Write("RealmSelectScreen: saving settings", ex); }
                // SV5: straight on to the realm's characters; Back there returns to the main menu.
                ScreenManager.Instance.NavigateReplace(new OnlineCharacterSelectScreen());
                break;

            case RealmJoinResult.Unauthorized:
                // Almost always an expired token — the only fix is a fresh login.
                ServerApiService.Logout();
                ScreenManager.Instance.NavigateReplace(
                    new LoginScreen(isLogin: true, notice: LF("mono.realm.unauthorized", realm.Name)));
                break;

            case RealmJoinResult.Insecure:
                _message = LF("mono.realm.insecure_refused", realm.Name);
                break;

            default:
                _message = LF("mono.realm.join_failed", realm.Name);
                _detail  = ServerApiService.LastError ?? "";
                break;
        }
    }

    private void HandleClick(Point pos)
    {
        for (int vi = 0; vi < MaxVisible; vi++)
        {
            int ri = vi + _scroll;
            if (ri >= _realms.Count) break;
            if (!CardRect(vi).Contains(pos)) continue;

            if (_selected == ri) Join();   // second click on the selected card joins
            else _selected = ri;
            return;
        }

        if (UpArrowRect().Contains(pos))   Scroll(-1);
        if (DownArrowRect().Contains(pos)) Scroll(1);
        if (JoinRect().Contains(pos))      Join();
        if (RefreshRect().Contains(pos))   StartLoad();
        if (BackRect().Contains(pos))      ScreenManager.Instance.GoBack();
    }

    private static bool CanJoin(RealmInfo r) => r.IsOnline && r.IsSecure;

    private RealmInfo? SelectedRealm => _selected >= 0 && _selected < _realms.Count ? _realms[_selected] : null;

    private void Join()
    {
        if (Busy || SelectedRealm is not { } realm || !CanJoin(realm)) return;
        _message = _detail = "";
        _joining  = realm;
        _joinTask = ServerApiService.JoinRealmAsync(realm);
    }

    private void Scroll(int delta)
    {
        _scroll = Math.Clamp(_scroll + delta, 0, Math.Max(0, _realms.Count - MaxVisible));
    }

    private void ClampScroll()
    {
        if (_selected < 0) return;
        if (_selected < _scroll) _scroll = _selected;
        if (_selected >= _scroll + MaxVisible) _scroll = _selected - MaxVisible + 1;
    }

    private bool Pressed(KeyboardState kb, Keys key) => kb.IsKeyDown(key) && !_prevKb.IsKeyDown(key);

    // ── Draw ──────────────────────────────────────────────────────────────────

    public override void Draw(SpriteBatch sb)
    {
        ScreenManager.Instance.GraphicsDevice.Clear(Theme.Background);
        sb.Begin();

        Gfx.Rect(sb, _px, _py, PanW, PanH, Theme.PanelBg);
        Gfx.Border(sb, new Rectangle(_px, _py, PanW, PanH), Theme.Gold);

        string title = L("mono.realm.title");
        var tSz = Assets.FontMedium.MeasureString(title);
        Gfx.Text(sb, Assets.FontMedium, title, new Vector2(_px + (PanW - tSz.X) / 2f, _py + 10), Theme.GoldSoft);
        Gfx.Rect(sb, _px + 20, _py + 50, PanW - 40, 1, Theme.Gold * 0.4f);

        if (_loadTask is not null)
            DrawCentered(sb, L("mono.realm.loading"), Theme.ForegroundDim);
        else if (!_loadFailed && _realms.Count == 0)
            DrawCentered(sb, L("mono.realm.none"), Theme.ForegroundDim);
        else
        {
            for (int vi = 0; vi < MaxVisible; vi++)
            {
                int ri = vi + _scroll;
                if (ri >= _realms.Count) break;
                DrawCard(sb, vi, _realms[ri], ri == _selected);
            }
            if (_scroll > 0) DrawArrow(sb, UpArrowRect(), "^");
            if (_scroll + MaxVisible < _realms.Count) DrawArrow(sb, DownArrowRect(), "v");
        }

        // Status / error line(s) above the button bar
        int msgY = _py + PanH - 78 - 10 - Assets.FontSmall.LineSpacing * 2;
        if (_joining is not null)
            Gfx.Text(sb, Assets.FontSmall, LF("mono.realm.joining", _joining.Name), new Vector2(_px + 30, msgY), Theme.GoldSoft);
        else
        {
            if (_message.Length > 0)
                Gfx.Text(sb, Assets.FontSmall, Ellipsize(_message, PanW - 60), new Vector2(_px + 30, msgY), Theme.Error);
            if (_detail.Length > 0)
                Gfx.Text(sb, Assets.FontSmall, Ellipsize(_detail, PanW - 60),
                    new Vector2(_px + 30, msgY + Assets.FontSmall.LineSpacing), Theme.ForegroundDim);
        }

        Gfx.Rect(sb, _px + 20, _py + PanH - 78, PanW - 40, 1, Theme.Gold * 0.3f);
        DrawButton(sb, JoinRect(),    L("mono.realm.join"),    !Busy && SelectedRealm is { } s && CanJoin(s));
        DrawButton(sb, RefreshRect(), L("mono.realm.refresh"), !Busy);
        DrawButton(sb, BackRect(),    L("mono.realm.back"),    !Busy);

        Gfx.Text(sb, Assets.FontSmall, L("mono.realm.hint"), new Vector2(_px + 14, _py + PanH - 20), Theme.ForegroundDim);

        sb.End();
    }

    private void DrawCard(SpriteBatch sb, int visualIdx, RealmInfo realm, bool sel)
    {
        var r = CardRect(visualIdx);
        bool joinable = CanJoin(realm);
        float a = joinable ? 1f : 0.6f;

        Gfx.Rect(sb, r, sel ? Theme.BlueActive : Theme.PanelDark);
        Gfx.Border(sb, r, sel ? Theme.Gold : Theme.Gold * 0.25f);
        if (sel) Gfx.Rect(sb, r.X, r.Y, 4, r.Height, Theme.Gold);

        Gfx.Text(sb, Assets.FontNormal, realm.Name, new Vector2(r.X + 14, r.Y + 8),
            (sel ? Theme.GoldSoft : Theme.Foreground) * a);

        // Sub line: host, plus why it can't be joined when that applies
        string host = Uri.TryCreate(realm.Url, UriKind.Absolute, out var uri) ? uri.Authority : realm.Url;
        string sub = realm.IsSecure ? host : $"{host}  -  {L("mono.realm.insecure")}";
        Gfx.Text(sb, Assets.FontSmall, sub, new Vector2(r.X + 14, r.Y + 34),
            realm.IsSecure ? Theme.ForegroundDim : Theme.Error);

        // Population badge (right): coloured dot + label
        string label = L(realm.Population switch
        {
            RealmPopulation.Offline => "mono.realm.pop.offline",
            RealmPopulation.Empty   => "mono.realm.pop.empty",
            RealmPopulation.Low     => "mono.realm.pop.low",
            RealmPopulation.Medium  => "mono.realm.pop.medium",
            _                       => "mono.realm.pop.high",
        });
        var lSz = Assets.FontNormal.MeasureString(label);
        var lPos = new Vector2(r.Right - lSz.X - 16, r.Y + (CardH - lSz.Y) / 2f);
        Color c = PopulationColor(realm.Population);
        sb.Draw(Assets.Dot, new Rectangle((int)lPos.X - 18, r.Y + CardH / 2 - 5, 10, 10), c);
        Gfx.Text(sb, Assets.FontNormal, label, lPos, c);
    }

    // Same palette as Wpf's LobbyInfo.PopulationBrush.
    private static Color PopulationColor(RealmPopulation p) => p switch
    {
        RealmPopulation.Empty  => new Color(0x6B, 0x72, 0x80),
        RealmPopulation.Low    => new Color(0x56, 0xC1, 0x64),
        RealmPopulation.Medium => new Color(0xE1, 0xC4, 0x81),
        RealmPopulation.High   => new Color(0xCF, 0x47, 0x58),
        _                      => Theme.ForegroundDim,
    };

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

    private static string Ellipsize(string text, int maxPx)
    {
        text = Assets.SafeString(text.ReplaceLineEndings(" "));
        if (Assets.FontSmall.MeasureString(text).X <= maxPx) return text;
        while (text.Length > 0 && Assets.FontSmall.MeasureString(text + "...").X > maxPx)
            text = text[..^1];
        return text + "...";
    }

    private static string L(string key) => WorldDataService.Localize(key);
    private static string LF(string key, params object[] args) => WorldDataService.LocalizeFormat(key, args);

    // ── Rectangles ────────────────────────────────────────────────────────────

    private Rectangle CardRect(int visualIdx) =>
        new(_px + ListX, _py + ListTopY + visualIdx * (CardH + CardGap), ListW - 40, CardH);

    private Rectangle UpArrowRect()   => new(_px + PanW - 60, _py + ListTopY, 30, 24);
    private Rectangle DownArrowRect() => new(_px + PanW - 60, _py + ListTopY + MaxVisible * (CardH + CardGap) - CardGap - 24, 30, 24);

    private int BtnY => _py + PanH - 68;
    private const int BtnH = 48, BtnW = 180, BtnGap = 10;

    private Rectangle JoinRect()    => new(_px + 30,                     BtnY, BtnW, BtnH);
    private Rectangle RefreshRect() => new(_px + 30 + BtnW + BtnGap,     BtnY, BtnW, BtnH);
    private Rectangle BackRect()    => new(_px + 30 + 2 * (BtnW + BtnGap), BtnY, BtnW, BtnH);
}
