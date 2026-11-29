using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myria.Mono.Lib.Net;
using Myria.Mono.Services;

namespace Myria.Mono.UI;

public enum GuildActionKind { None, Select, Promote, Demote, Kick, MakeLeader, Leave, Disband, Accept, Decline, Close }

/// <summary>What a click in the guild window asks for. <see cref="Name"/>: the member it's about;
/// <see cref="InviteId"/>: the invite (Accept, Decline).</summary>
public readonly record struct GuildAction(GuildActionKind Kind, string? Name = null, int InviteId = 0);

/// <summary>
/// The guild window (MP7, online only). In a guild: name and tag, the roster (rank, level, online)
/// and, for the selected member, the rank actions; Leave or Disband. Without one: the pending
/// invites with Accept/Decline, and how to found a guild. The realm decides everything.
/// </summary>
public sealed class GuildOverlay
{
    public const int Width = 620, Height = 470;
    private const int RowH = 20, Pad = 16, ListTop = 64, ListRows = 15;

    private readonly List<(Rectangle Rect, GuildAction Action)> _hits = new();
    private int _scroll;

    public string? Selected { get; private set; }

    public void Reset() { _scroll = 0; Selected = null; }
    public void Select(string? name) => Selected = name;
    public void Scroll(int notches, int count) => _scroll = Math.Clamp(_scroll - notches, 0, Math.Max(0, count - ListRows));

    public GuildAction Click(Point at)
    {
        foreach (var (rect, action) in _hits)
            if (rect.Contains(at)) return action;
        return default;
    }

    public static Rectangle Bounds(int sw, int sh) => new((sw - Width) / 2, (sh - Height) / 2, Width, Height);

    public void Draw(SpriteBatch sb, int sw, int sh, GuildInfo info, string me, Point mouse)
    {
        _hits.Clear();
        var r = Bounds(sw, sh);
        Gfx.Rect(sb, r, Theme.PanelDark * 0.97f);
        Gfx.Border(sb, r, Theme.Gold);
        if (info.Guild is { } guild) DrawGuild(sb, r, guild, me, mouse);
        else DrawInvites(sb, r, info.Invites, mouse);

        var close = new Rectangle(r.Right - Pad - 110, r.Bottom - 40, 110, 28);
        Button(sb, close, L("mono.guild.close"), close.Contains(mouse));
        _hits.Add((close, new GuildAction(GuildActionKind.Close)));
    }

    private void DrawGuild(SpriteBatch sb, Rectangle r, GuildState guild, string me, Point mouse)
    {
        var small = Assets.FontSmall;
        Gfx.Text(sb, Assets.FontNormal, Assets.SafeString($"{guild.Name}  <{guild.Tag}>"), new Vector2(r.X + Pad, r.Y + 12), Theme.GoldSoft);
        int online = guild.Members.Count(m => m.Online);
        Gfx.Text(sb, small, Assets.SafeString(LF("mono.guild.summary", L($"mono.guild.rank.{guild.MyRank}"), guild.Members.Count, online)),
                 new Vector2(r.X + Pad, r.Y + 40), Theme.ForegroundDim);

        int x = r.X + Pad, top = r.Y + ListTop, w = Width - 2 * Pad;
        Gfx.Rect(sb, x, top + 18, w, 1, Theme.Gold * 0.4f);
        Gfx.Text(sb, small, L("mono.guild.col_name"), new Vector2(x + 4, top), Theme.Gold);
        Gfx.Text(sb, small, L("mono.guild.col_rank"), new Vector2(x + 230, top), Theme.Gold);
        Gfx.Text(sb, small, L("mono.guild.col_level"), new Vector2(x + 350, top), Theme.Gold);

        if (Selected is not null && guild.Members.All(m => !Same(m.Name, Selected))) Selected = null;
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, guild.Members.Count - ListRows));
        for (int row = 0; row < ListRows && _scroll + row < guild.Members.Count; row++)
        {
            var m = guild.Members[_scroll + row];
            var rect = new Rectangle(x, top + 24 + row * RowH, w, RowH - 2);
            if (Same(m.Name, Selected)) Gfx.Rect(sb, rect, Theme.Gold * 0.25f);
            else if (rect.Contains(mouse)) Gfx.Rect(sb, rect, Theme.NavHover);
            var col = m.Online ? Theme.Foreground : Theme.ForegroundDim;
            Gfx.Text(sb, small, Assets.SafeString(m.Name), new Vector2(x + 4, rect.Y + 2), col);
            Gfx.Text(sb, small, L($"mono.guild.rank.{m.Rank}"), new Vector2(x + 230, rect.Y + 2), col);
            Gfx.Text(sb, small, m.Level.ToString(), new Vector2(x + 350, rect.Y + 2), col);
            Gfx.Text(sb, small, m.Online ? L("mono.guild.online") : L("mono.guild.offline"), new Vector2(x + 420, rect.Y + 2),
                     m.Online ? new Color(120, 225, 120) : Theme.ForegroundDim);
            _hits.Add((rect, new GuildAction(GuildActionKind.Select, m.Name)));
        }

        int by = r.Bottom - 76;
        if (Selected is { } name && !Same(name, me))
        {
            int bx = x;
            foreach (var (kind, key) in new[] { (GuildActionKind.Promote, "promote"), (GuildActionKind.Demote, "demote"),
                                                (GuildActionKind.Kick, "kick"), (GuildActionKind.MakeLeader, "make_leader") })
            {
                var b = new Rectangle(bx, by, 120, 26);
                Button(sb, b, L($"mono.guild.{key}"), b.Contains(mouse));
                _hits.Add((b, new GuildAction(kind, name)));
                bx += 126;
            }
        }
        else Gfx.Text(sb, small, L("mono.guild.hint"), new Vector2(x, by + 4), Theme.ForegroundDim);

        bool leader = guild.MyRank == GuildRank.Leader;
        var leave = new Rectangle(x, r.Bottom - 40, 140, 28);
        Button(sb, leave, L(leader ? "mono.guild.disband" : "mono.guild.leave"), leave.Contains(mouse));
        _hits.Add((leave, new GuildAction(leader ? GuildActionKind.Disband : GuildActionKind.Leave)));
    }

    private void DrawInvites(SpriteBatch sb, Rectangle r, List<GuildInviteState> invites, Point mouse)
    {
        var small = Assets.FontSmall;
        Gfx.Text(sb, Assets.FontNormal, L("mono.guild.title_none"), new Vector2(r.X + Pad, r.Y + 12), Theme.GoldSoft);
        Gfx.Text(sb, small, L("mono.guild.how_to_found"), new Vector2(r.X + Pad, r.Y + 40), Theme.ForegroundDim);

        int x = r.X + Pad, top = r.Y + ListTop + 10, w = Width - 2 * Pad;
        Gfx.Text(sb, small, L("mono.guild.invites"), new Vector2(x, top), Theme.Gold);
        Gfx.Rect(sb, x, top + 18, w, 1, Theme.Gold * 0.4f);
        if (invites.Count == 0)
            Gfx.Text(sb, small, L("mono.guild.no_invites"), new Vector2(x + 4, top + 26), Theme.ForegroundDim);
        for (int i = 0; i < invites.Count && i < ListRows; i++)
        {
            var inv = invites[i];
            int y = top + 24 + i * 30;
            Gfx.Text(sb, small, Assets.SafeString(LF("mono.guild.invite_line", inv.GuildName, inv.Tag, inv.Inviter)),
                     new Vector2(x + 4, y + 6), Theme.Foreground);
            var accept  = new Rectangle(x + w - 216, y, 104, 26);
            var decline = new Rectangle(x + w - 106, y, 104, 26);
            Button(sb, accept, L("mono.guild.accept"), accept.Contains(mouse));
            Button(sb, decline, L("mono.guild.decline"), decline.Contains(mouse));
            _hits.Add((accept, new GuildAction(GuildActionKind.Accept, InviteId: inv.Id)));
            _hits.Add((decline, new GuildAction(GuildActionKind.Decline, InviteId: inv.Id)));
        }
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static void Button(SpriteBatch sb, Rectangle r, string label, bool hover)
    {
        Gfx.Rect(sb, r, hover ? Theme.NavHover : Theme.PanelDark);
        Gfx.Border(sb, r, Theme.Gold * (hover ? 0.9f : 0.5f));
        Gfx.TextCentered(sb, Assets.FontSmall, Assets.SafeString(label), r, Theme.Foreground);
    }

    private static string L(string key) => WorldDataService.Localize(key);
    private static string LF(string key, params object[] args) => WorldDataService.LocalizeFormat(key, args);
}
