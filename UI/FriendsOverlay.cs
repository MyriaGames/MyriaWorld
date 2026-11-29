using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Mono.Lib.Net;
using Myria.Mono.Services;

namespace Myria.Mono.UI;

public enum FriendActionKind { None, Tab, Remove, Accept, Decline, Withdraw, Unblock, Close }

/// <summary>What a click in the friends window asks for; <see cref="Name"/>: the character, or the tab.</summary>
public readonly record struct FriendAction(FriendActionKind Kind, string? Name = null, int Tab = 0);

/// <summary>
/// The friends window (MP8, online only): friends (online first, with where they are), requests
/// (incoming to accept or decline, outgoing to withdraw) and blocked characters. The realm decides
/// everything; adding and blocking go by chat command (<c>/friend add name</c>, <c>/block name</c>).
/// </summary>
public sealed class FriendsOverlay
{
    public const int Width = 560, Height = 470;
    private const int RowH = 26, Pad = 16, ListTop = 76, ListRows = 13;

    private readonly List<(Rectangle Rect, FriendAction Action)> _hits = new();
    private int _scroll;

    /// <summary>0: friends, 1: requests, 2: blocked.</summary>
    public int Tab { get; private set; }

    public void Reset() { _scroll = 0; Tab = 0; }
    public void ShowTab(int tab) { Tab = tab; _scroll = 0; }
    public void Scroll(int notches, int count) => _scroll = Math.Clamp(_scroll - notches, 0, Math.Max(0, count - ListRows));

    public FriendAction Click(Point at)
    {
        foreach (var (rect, action) in _hits)
            if (rect.Contains(at)) return action;
        return default;
    }

    public static Rectangle Bounds(int sw, int sh) => new((sw - Width) / 2, (sh - Height) / 2, Width, Height);

    /// <summary>How many rows the current tab lists (for scrolling).</summary>
    public int Rows(FriendsInfo f) => Tab switch
    {
        0 => f.Friends.Count,
        1 => f.Incoming.Count + f.Outgoing.Count,
        _ => f.Blocked.Count,
    };

    public void Draw(SpriteBatch sb, int sw, int sh, FriendsInfo f, Point mouse)
    {
        _hits.Clear();
        var r = Bounds(sw, sh);
        var small = Assets.FontSmall;
        Gfx.Rect(sb, r, Theme.PanelDark * 0.97f);
        Gfx.Border(sb, r, Theme.Gold);
        Gfx.Text(sb, Assets.FontNormal, L("mono.friends.title"), new Vector2(r.X + Pad, r.Y + 12), Theme.GoldSoft);

        int x = r.X + Pad, w = Width - 2 * Pad;
        string[] tabs = [LF("mono.friends.tab_friends", f.Friends.Count(x => x.Online), f.Friends.Count),
                         LF("mono.friends.tab_requests", f.Incoming.Count), LF("mono.friends.tab_blocked", f.Blocked.Count)];
        for (int i = 0; i < tabs.Length; i++)
        {
            var t = new Rectangle(x + i * 170, r.Y + 40, 164, 26);
            Gfx.Rect(sb, t, i == Tab ? Theme.Gold * 0.3f : t.Contains(mouse) ? Theme.NavHover : Theme.PanelDark);
            Gfx.Border(sb, t, Theme.Gold * 0.6f);
            Gfx.TextCentered(sb, small, Assets.SafeString(tabs[i]), t, Theme.Foreground);
            _hits.Add((t, new FriendAction(FriendActionKind.Tab, Tab: i)));
        }

        // (text, sub text, colour, buttons)
        var rows = new List<(string Text, string? Sub, Color Color, (string Label, FriendAction Action)[] Buttons)>();
        switch (Tab)
        {
            case 0:
                foreach (var fr in f.Friends)
                    rows.Add((LF("mono.world.player_label", fr.Name, fr.Level),
                              fr.Online ? fr.Place ?? L("mono.guild.online") : L("mono.guild.offline"),
                              fr.Online ? new Color(120, 225, 120) : Theme.ForegroundDim,
                              [(L("mono.friends.remove"), new FriendAction(FriendActionKind.Remove, fr.Name))]));
                if (f.Friends.Count == 0) rows.Add((L("mono.friends.none"), null, Theme.ForegroundDim, []));
                break;
            case 1:
                foreach (var name in f.Incoming)
                    rows.Add((name, L("mono.friends.wants_to_be_friends"), Theme.Foreground,
                              [(L("mono.friends.accept"), new FriendAction(FriendActionKind.Accept, name)),
                               (L("mono.friends.decline"), new FriendAction(FriendActionKind.Decline, name))]));
                foreach (var name in f.Outgoing)
                    rows.Add((name, L("mono.friends.asked"), Theme.ForegroundDim,
                              [(L("mono.friends.withdraw"), new FriendAction(FriendActionKind.Withdraw, name))]));
                if (rows.Count == 0) rows.Add((L("mono.friends.no_requests"), null, Theme.ForegroundDim, []));
                break;
            default:
                foreach (var name in f.Blocked)
                    rows.Add((name, null, Theme.Foreground, [(L("mono.friends.unblock"), new FriendAction(FriendActionKind.Unblock, name))]));
                if (f.Blocked.Count == 0) rows.Add((L("mono.friends.none_blocked"), null, Theme.ForegroundDim, []));
                break;
        }

        int top = r.Y + ListTop;
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, rows.Count - ListRows));
        for (int i = 0; i < ListRows && _scroll + i < rows.Count; i++)
        {
            var row = rows[_scroll + i];
            int y = top + i * RowH;
            Gfx.Text(sb, small, Assets.SafeString(row.Text), new Vector2(x + 4, y + 5), row.Color);
            if (row.Sub is { } sub) Gfx.Text(sb, small, Assets.SafeString(sub), new Vector2(x + 200, y + 5), Theme.ForegroundDim);
            int bx = x + w;
            foreach (var (label, action) in row.Buttons.Reverse())
            {
                bx -= 96;
                var b = new Rectangle(bx, y + 1, 92, 22);
                Button(sb, b, label, b.Contains(mouse));
                _hits.Add((b, action));
            }
        }

        Gfx.Text(sb, small, L("mono.friends.hint"), new Vector2(x, r.Bottom - 34), Theme.ForegroundDim);
        var close = new Rectangle(r.Right - Pad - 110, r.Bottom - 40, 110, 28);
        Button(sb, close, L("mono.guild.close"), close.Contains(mouse));
        _hits.Add((close, new FriendAction(FriendActionKind.Close)));
    }

    private static void Button(SpriteBatch sb, Rectangle r, string label, bool hover)
    {
        Gfx.Rect(sb, r, hover ? Theme.NavHover : Theme.PanelDark);
        Gfx.Border(sb, r, Theme.Gold * (hover ? 0.9f : 0.5f));
        Gfx.TextCentered(sb, Assets.FontSmall, Assets.SafeString(label), r, Theme.Foreground);
    }

    private static string L(string key) => WorldDataService.Localize(key);
    private static string LF(string key, params object[] args) => WorldDataService.LocalizeFormat(key, args);
}
