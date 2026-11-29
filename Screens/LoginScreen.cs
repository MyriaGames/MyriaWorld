using System.Text.RegularExpressions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Myria.Mono.Services;
using Myria.Mono.UI;

namespace Myria.Mono.Screens;

/// <summary>
/// Serves as both the Login and Register screens — same layout, different title/actions.
/// SV2: talks to the auth server through <see cref="ServerApiService"/>. The request runs as a
/// Task polled from <see cref="Update"/> so every state change happens on the game thread.
/// On success the server address and username are remembered and the screen is replaced by
/// <see cref="RealmSelectScreen"/> (SV3).
/// </summary>
public partial class LoginScreen : Screen
{
    // Mirrors Myria.Server.Auth's RegisterRequest validation so obvious mistakes are reported
    // instantly instead of after a round trip. The server stays authoritative.
    private const int UsernameMin = 3, UsernameMax = 50;
    private const int PasswordMin = 8, PasswordMax = 128;
    [GeneratedRegex(@"^[\p{L}\p{N}_-]+$")]
    private static partial Regex UsernamePattern();

    private const int MessageLines = 3;

    private readonly bool _isLogin;

    private Rectangle _panel;
    private UiTextBox _tbServer   = null!;
    private UiTextBox _tbUsername = null!;
    private UiTextBox _tbPassword = null!;
    private UiButton  _btnAction  = null!;
    private UiButton  _btnCancel  = null!;
    private UiTextBox[] _fields   = [];

    private string _serverMsg   = "";
    private string _usernameMsg = "";
    private string _passwordMsg = "";
    private string _generalMsg  = "";
    private string _detailMsg   = "";

    private Task<AuthResult>? _pending;
    private string _pendingServer = "";
    private string _pendingUser   = "";

    private KeyboardState _prevKb;
    private int _sw, _sh;

    // Decorative element positions
    private Vector2 _dotPos, _titlePos, _dividerPos;

    /// <param name="notice">Optional message shown on open, e.g. why the player was sent back here.</param>
    public LoginScreen(bool isLogin, string? notice = null)
    {
        _isLogin    = isLogin;
        _generalMsg = notice ?? "";
    }

    public override void LoadContent()
    {
        var vp = ScreenManager.Instance.GraphicsDevice.Viewport;
        _sw = vp.Width;
        _sh = vp.Height;

        const int panelW  = 360;
        const int padding = 24;

        int panelH  = EstimatePanelHeight();
        int panelX  = (_sw - panelW) / 2;
        int panelY  = Math.Max(8, (_sh - panelH) / 2);
        _panel = new Rectangle(panelX, panelY, panelW, panelH);

        int px = panelX + padding;
        int pw = panelW - padding * 2;

        // Title row
        int titleRowY = panelY + padding;
        int dotSize = 26;
        _dotPos   = new Vector2(px, titleRowY + 2);
        _titlePos = new Vector2(px + dotSize + 12, titleRowY + 2);

        // Divider below title
        int divY = titleRowY + Assets.FontMedium.LineSpacing + 14;
        _dividerPos = new Vector2(px, divY);

        int y = divY + 24;

        const int fieldH   = 42;
        const int labelGap = 6;
        const int msgH     = 18;
        const int fieldGap = 8;

        // Server field (optional — empty means the official server)
        y += Assets.FontNormal.LineSpacing + labelGap;
        _tbServer = new UiTextBox(new Rectangle(px, y, pw, fieldH), Assets.FontNormal)
        {
            Placeholder = L("mono.login.server_placeholder"),
            MaxLength   = 256,
            Text        = SettingsService.Current.ServerAddress ?? "",
        };
        y += fieldH + fieldGap + msgH + 12;

        // Username field
        y += Assets.FontNormal.LineSpacing + labelGap;
        _tbUsername = new UiTextBox(new Rectangle(px, y, pw, fieldH), Assets.FontNormal)
        {
            MaxLength = UsernameMax,
            Text      = SettingsService.Current.LastUsername ?? "",
        };
        y += fieldH + fieldGap + msgH + 12;

        // Password field
        y += Assets.FontNormal.LineSpacing + labelGap;
        _tbPassword = new UiTextBox(new Rectangle(px, y, pw, fieldH), Assets.FontNormal)
        {
            IsPassword = true,
            MaxLength  = PasswordMax,
        };
        y += fieldH + fieldGap;

        // General message block (server responses), then the buttons
        y += Assets.FontSmall.LineSpacing * MessageLines + 12;

        const int btnH    = 42;
        const int btnGap  = 12;
        int halfW = (pw - btnGap) / 2;

        _btnAction = new UiButton(new Rectangle(px, y, halfW, btnH), ActionLabel(), Assets.FontNormal, OnAction);
        _btnCancel = new UiButton(new Rectangle(px + halfW + btnGap, y, halfW, btnH),
            L("mono.common.cancel"), Assets.FontNormal, OnCancel);

        _fields = [_tbServer, _tbUsername, _tbPassword];
        // Returning players only need to type the password.
        (_tbUsername.Text.Length > 0 ? _tbPassword : _tbUsername).Focused = true;
    }

    public override void OnEnter()
    {
        Game1.Instance.IsMouseVisible = true;
        // Swallow keys still held from the previous screen (e.g. Enter on the main menu).
        _prevKb = Keyboard.GetState();
    }

    private static int EstimatePanelHeight()
    {
        const int padding  = 24;
        const int titleH   = 30;
        const int dividerH = 24;
        int sectionH = Assets.FontNormal.LineSpacing + 6 + 42 + 8 + 18 + 12; // label + gap + field + gap + msg + margin
        int lastSectionH = Assets.FontNormal.LineSpacing + 6 + 42 + 8;
        int messageH = Assets.FontSmall.LineSpacing * MessageLines + 12;
        const int buttonsH = 42;
        return padding + titleH + dividerH + sectionH * 2 + lastSectionH + messageH + buttonsH + padding;
    }

    public override void Update(GameTime gt)
    {
        var kb = Keyboard.GetState();

        if (_pending is { IsCompleted: true })
        {
            // AuthenticateAsync catches everything, so this never throws.
            var result = _pending.GetAwaiter().GetResult();
            _pending = null;
            OnResult(result);
        }

        bool busy = _pending is not null;
        foreach (var f in _fields) f.Enabled = !busy;
        _btnAction.Enabled = !busy;
        _btnCancel.Enabled = !busy;

        foreach (var f in _fields) f.Update(gt);
        _btnAction.Update();
        _btnCancel.Update();

        if (!busy)
        {
            if (Pressed(kb, Keys.Tab))
                CycleFocus(kb.IsKeyDown(Keys.LeftShift) || kb.IsKeyDown(Keys.RightShift) ? -1 : 1);
            if (Pressed(kb, Keys.Enter))
                OnAction();
            if (Pressed(kb, Keys.Escape))
                OnCancel();
        }

        _prevKb = kb;
    }

    private bool Pressed(KeyboardState kb, Keys key) => kb.IsKeyDown(key) && !_prevKb.IsKeyDown(key);

    private void CycleFocus(int dir)
    {
        int idx = Array.FindIndex(_fields, f => f.Focused);
        int next = idx < 0 ? 0 : (idx + dir + _fields.Length) % _fields.Length;
        foreach (var f in _fields) f.Focused = false;
        _fields[next].Focused = true;
    }

    public override void Draw(SpriteBatch sb)
    {
        ScreenManager.Instance.GraphicsDevice.Clear(Theme.Background);

        sb.Begin();

        // Subtle background tint
        Gfx.Rect(sb, 0, 0, _sw, _sh, new Color(10, 9, 14, 180));

        // Panel
        Gfx.Rect(sb, _panel, Theme.PanelBg);
        Gfx.Border(sb, _panel, Theme.Gold);

        // Decorative inner ellipses (top-right corner of panel, clipped by panel border)
        int ex = _panel.Right - 78;
        int ey = _panel.Y - 92;
        DrawEllipseArc(sb, ex, ey, 190, 190, Theme.Gold * 0.16f, _panel);
        DrawEllipseArc(sb, _panel.Right - 26, _panel.Y - 44, 126, 126, Theme.Gold * 0.12f, _panel);

        // Circle dot + title
        int dotSize = 26;
        sb.Draw(Assets.Dot, new Rectangle((int)_dotPos.X, (int)_dotPos.Y, dotSize, dotSize), Theme.GoldSoft);
        string title = L(_isLogin ? "mono.mainmenu.login" : "mono.mainmenu.register");
        Gfx.Text(sb, Assets.FontMedium, title, _titlePos, Theme.GoldSoft);

        // Divider
        int px = _panel.X + 24;
        int pr = _panel.Right - 24;
        int dy = (int)_dividerPos.Y;
        Gfx.Rect(sb, px, dy, pr - px, 1, Theme.Gold * 0.65f);
        Gfx.Diamond(sb, new Vector2((_panel.X + _panel.Right) / 2f, dy), 8, Theme.GoldSoft);

        DrawField(sb, _tbServer,   L("mono.login.server"),   _serverMsg);
        DrawField(sb, _tbUsername, L("mono.login.username"), _usernameMsg);
        DrawField(sb, _tbPassword, L("mono.login.password"), _passwordMsg);

        // General message block between the password field and the buttons
        int msgTop = _tbPassword.Bounds.Bottom + 10;
        if (_pending is not null)
        {
            Gfx.Text(sb, Assets.FontSmall, L("mono.login.connecting"), new Vector2(px, msgTop), Theme.GoldSoft);
        }
        else
        {
            var lines = Wrap(_generalMsg, pr - px, Assets.FontSmall).ToList();
            if (_detailMsg.Length > 0)
                lines.AddRange(Wrap(_detailMsg, pr - px, Assets.FontSmall));
            for (int i = 0; i < Math.Min(lines.Count, MessageLines); i++)
                Gfx.Text(sb, Assets.FontSmall, lines[i],
                    new Vector2(px, msgTop + i * Assets.FontSmall.LineSpacing),
                    i == 0 || _detailMsg.Length == 0 ? Theme.Error : Theme.ForegroundDim);
        }

        _btnAction.Draw(sb);
        _btnCancel.Draw(sb);

        sb.End();
    }

    private static void DrawField(SpriteBatch sb, UiTextBox box, string label, string error)
    {
        int px = box.Bounds.X;
        int labelY = box.Bounds.Y - Assets.FontNormal.LineSpacing - 6;
        Gfx.Text(sb, Assets.FontNormal, label, new Vector2(px, labelY), Theme.Foreground);
        box.Draw(sb);
        if (error.Length > 0)
            Gfx.Text(sb, Assets.FontSmall, error, new Vector2(px, box.Bounds.Bottom + 4), Theme.Error);
    }

    public override void OnTextInput(char c)
    {
        if (_pending is not null) return;
        foreach (var f in _fields) f.OnTextInput(c);
    }

    // ── Actions ───────────────────────────────────────────────────────────────

    private void OnAction()
    {
        if (_pending is not null) return;

        _serverMsg = _usernameMsg = _passwordMsg = _generalMsg = _detailMsg = "";

        string server   = _tbServer.Text.Trim();
        string username = _tbUsername.Text.Trim();
        string password = _tbPassword.Text;

        if (!ServerApiService.IsValidAddress(server)) { _serverMsg = L("mono.login.server_invalid"); return; }
        if (username.Length == 0) { _usernameMsg = L("mono.login.username_required"); return; }
        if (password.Length == 0) { _passwordMsg = L("mono.login.password_required"); return; }

        if (!_isLogin)
        {
            if (username.Length < UsernameMin || !UsernamePattern().IsMatch(username))
            { _usernameMsg = L("mono.login.username_rules"); return; }
            if (password.Length < PasswordMin)
            { _passwordMsg = L("mono.login.password_rules"); return; }
        }

        ServerApiService.AuthBaseUrl = ServerApiService.ResolveAuthBaseUrl(server);
        _pendingServer = server;
        _pendingUser   = username;
        _pending = _isLogin
            ? ServerApiService.LoginAsync(username, password)
            : ServerApiService.RegisterAsync(username, password);
    }

    private void OnResult(AuthResult result)
    {
        if (result == AuthResult.Success)
        {
            SettingsService.Current.ServerAddress = _pendingServer;
            SettingsService.Current.LastUsername  = ServerApiService.LastUsername ?? _pendingUser;
            try { SettingsService.Save(); }
            // Login itself succeeded; failing to remember the address is not worth blocking on.
            catch (Exception ex) { CrashLogService.Write("LoginScreen: saving settings", ex); }

            _tbPassword.Text = "";
            // Replace (not push) so Back on the realm screen returns to the main menu.
            ScreenManager.Instance.NavigateReplace(new RealmSelectScreen());
            return;
        }

        // A failed attempt must not leave later requests pointed at an address that was never
        // confirmed to work — fall back to the last one that did.
        ServerApiService.AuthBaseUrl = ServerApiService.ResolveAuthBaseUrl(SettingsService.Current.ServerAddress);

        string server = ServerApiService.LastError ?? "";
        switch (result)
        {
            case AuthResult.InvalidCredentials:
                _generalMsg = L("mono.login.invalid_credentials");
                _tbPassword.Text = "";
                FocusOnly(_tbPassword);
                break;
            case AuthResult.Conflict:
                _usernameMsg = L("mono.login.username_taken");
                FocusOnly(_tbUsername);
                break;
            case AuthResult.ValidationError:
                // The server's own message is the useful part here (e.g. which rule failed).
                _generalMsg = server.Length > 0 ? server : L("mono.login.validation_failed");
                break;
            case AuthResult.PasswordChangeRequired:
                _generalMsg = L("mono.login.password_change_required");
                break;
            case AuthResult.TooManyAttempts:
                _generalMsg = L("mono.login.too_many_attempts");
                break;
            case AuthResult.Outdated:
                _generalMsg = L("mono.login.outdated");
                _detailMsg  = server;
                break;
            default:
                _generalMsg = L("mono.login.server_unreachable");
                _detailMsg  = server;
                break;
        }
    }

    private void FocusOnly(UiTextBox box)
    {
        foreach (var f in _fields) f.Focused = false;
        box.Focused = true;
    }

    private void OnCancel()
    {
        if (_pending is not null) return;
        ScreenManager.Instance.GoBack();
    }

    private string ActionLabel() => L(_isLogin ? "mono.mainmenu.login" : "mono.mainmenu.register");

    private static string L(string key) => WorldDataService.Localize(key);

    private static IEnumerable<string> Wrap(string text, int maxPx, SpriteFont font)
    {
        if (string.IsNullOrEmpty(text)) yield break;
        foreach (var paragraph in Assets.SafeString(text).Split('\n'))
        {
            string line = "";
            foreach (var word in paragraph.Split(' '))
            {
                string candidate = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && font.MeasureString(candidate).X > maxPx)
                {
                    yield return line;
                    line = word;
                }
                else line = candidate;
            }
            if (line.Length > 0) yield return line;
        }
    }

    private static void DrawEllipseArc(SpriteBatch sb, int cx, int cy, int rx, int ry, Color c, Rectangle clip)
    {
        const int segments = 48;
        Vector2 prev = new Vector2(cx + rx, cy);
        for (int i = 1; i <= segments; i++)
        {
            float angle = MathF.PI * 2f * i / segments;
            var next = new Vector2(cx + MathF.Cos(angle) * rx, cy + MathF.Sin(angle) * ry);
            if (clip.Contains((int)next.X, (int)next.Y) || clip.Contains((int)prev.X, (int)prev.Y))
                Gfx.Line(sb, prev, next, c);
            prev = next;
        }
    }
}
